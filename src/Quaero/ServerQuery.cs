using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Quaero;

public enum ServerKind { SqlServer, OdbcDriver, OdbcText }

/// <summary>
/// A saved way into one database (3352A). The password is not part of it: it lives in Windows' Credential Manager
/// (3z, 3353A), and the connection text of an ODBC connection is saved without its PWD part.
/// </summary>
public sealed record ServerConnection(
    string Name, ServerKind Kind, string Server = "", string Database = "", string Driver = "", string Text = "",
    bool WindowsSignIn = true, string User = "", bool TrustCertificate = false, bool AllowChanges = false)
{
    private const string DefaultSqlServerDriver = "ODBC Driver 18 for SQL Server";

    /// <summary>
    /// Every kind goes through ODBC, so nothing of Microsoft's ships with Quaero (the SqlClient package carries a native
    /// DLL under Microsoft's own terms). "SQL Server" is the form that picks Microsoft's newest installed driver itself.
    /// </summary>
    public string ConnectionString(string? password) => Kind switch
    {
        ServerKind.SqlServer => Odbc(SqlServerDriver(InstalledDrivers()) ?? DefaultSqlServerDriver, password)
                                + (TrustCertificate ? "TrustServerCertificate=yes;" : "")
                                // a hint for servers that route reads to a replica; the real guard is ReadOnlyGuard
                                + (AllowChanges ? "" : "ApplicationIntent=ReadOnly;"),
        ServerKind.OdbcDriver => Odbc(Driver, password),
        _ => password == null ? Text : $"{Text.TrimEnd().TrimEnd(';')};Pwd={Braced(password)}",
    };

    private string Odbc(string driver, string? password) =>
        $"Driver={Braced(driver)};Server={Braced(Server)};"
        + (Database.Length > 0 ? $"Database={Braced(Database)};" : "")
        + (WindowsSignIn ? "Trusted_Connection=yes;" : $"Uid={Braced(User)};Pwd={Braced(password ?? "")};");

    /// <summary>Microsoft's newest "ODBC Driver N for SQL Server" among the installed drivers, if any.</summary>
    public static string? SqlServerDriver(IEnumerable<string> installed) =>
        installed.Select(d => (Name: d, Match: Regex.Match(d, @"^ODBC Driver (\d+) for SQL Server$")))
            .Where(d => d.Match.Success)
            .OrderByDescending(d => int.Parse(d.Match.Groups[1].Value))
            .Select(d => d.Name)
            .FirstOrDefault();

    private static string Braced(string value) => "{" + value.Replace("}", "}}") + "}";

    /// <summary>Opens the connection; a missing ODBC driver is named with what to do, not left to the driver's own error.</summary>
    public DbConnection Open(string? password)
    {
        var driver = Kind switch
        {
            ServerKind.SqlServer => SqlServerDriver(InstalledDrivers()) ?? DefaultSqlServerDriver,
            ServerKind.OdbcDriver => Driver,
            _ => Regex.Match(Text, @"(?i)\bdriver\s*=\s*\{?([^;}]+)").Groups[1].Value.Trim(),
        };
        if (driver.Length > 0 && !InstalledDrivers().Contains(driver, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The ODBC driver \"{driver}\" is not installed. Quaero is a 64-bit program, so only 64-bit drivers count; install the maker's 64-bit driver and try again.");

        var connection = new OdbcConnection(ConnectionString(password));
        try
        {
            connection.Open();
        }
        catch (OdbcException ex) when (ex.Message.Contains("SSL Provider", StringComparison.Ordinal))
        {
            connection.Dispose();
            throw new InvalidOperationException(
                ex.Message + " If you trust this server, tick \"Trust the server's certificate\" in the connection's settings.", ex);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        return connection;
    }

    public static IReadOnlyList<string> InstalledDrivers()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ODBC\ODBCINST.INI\ODBC Drivers");
        return key == null
            ? Array.Empty<string>()
            : key.GetValueNames().Where(n => key.GetValue(n) as string == "Installed").OrderBy(n => n).ToList();
    }

    /// <summary>Tables and views as schema.name, system schemas left out (3356A).</summary>
    public static IReadOnlyList<string> Tables(DbConnection connection)
    {
        var table = connection.GetSchema("Tables");
        var schemaColumn = table.Columns.Contains("TABLE_SCHEMA") ? "TABLE_SCHEMA" : "TABLE_SCHEM";
        return table.Rows.Cast<DataRow>()
            .Where(r => !((r["TABLE_TYPE"] as string) ?? "").Contains("SYSTEM", StringComparison.OrdinalIgnoreCase))
            .Select(r => (Schema: (r[schemaColumn] as string) ?? "", Name: (string)r["TABLE_NAME"]))
            .Where(t => !t.Schema.Equals("sys", StringComparison.OrdinalIgnoreCase)
                        && !t.Schema.Equals("INFORMATION_SCHEMA", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Schema.Length == 0 ? t.Name : $"{t.Schema}.{t.Name}")
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>
/// 3354A: a read-only connection runs only a single SELECT or WITH query. A look at the words outside quotes and comments,
/// not a parser: it refuses what it cannot tell apart from a write, and the real fence stays a read-only login on the server.
/// </summary>
public static class ReadOnlyGuard
{
    private static readonly HashSet<string> Writers = new(StringComparer.OrdinalIgnoreCase)
    {
        "insert", "update", "delete", "merge", "into", "drop", "alter", "create", "truncate", "exec", "execute", "grant",
        "revoke", "call",
    };

    public static bool IsReadOnly(string sql)
    {
        var words = new List<string>();
        var ended = false;
        for (var i = 0; i < sql.Length;)
        {
            var ch = sql[i];
            if (ch == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                var end = sql.IndexOf('\n', i);
                i = end < 0 ? sql.Length : end + 1;
            }
            else if (ch == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
            }
            else if (char.IsWhiteSpace(ch))
            {
                i++;
            }
            else if (ended)
            {
                return false;
            }
            else if (ch == ';')
            {
                ended = true;
                i++;
            }
            else if (ch is '\'' or '"' or '[')
            {
                var close = ch == '[' ? ']' : ch;
                var j = i + 1;
                for (; j < sql.Length; j++)
                {
                    if (sql[j] != close) continue;
                    // a doubled quote is a quote inside the text
                    if (ch != '[' && j + 1 < sql.Length && sql[j + 1] == close) j++;
                    else break;
                }
                i = j + 1;
            }
            else if (char.IsLetter(ch) || ch == '_')
            {
                var j = i;
                while (j < sql.Length && (char.IsLetterOrDigit(sql[j]) || sql[j] == '_')) j++;
                words.Add(sql[i..j]);
                i = j;
            }
            else
            {
                i++;
            }
        }
        return words.Count > 0
               && (words[0].Equals("select", StringComparison.OrdinalIgnoreCase) || words[0].Equals("with", StringComparison.OrdinalIgnoreCase))
               && !words.Any(Writers.Contains);
    }
}
