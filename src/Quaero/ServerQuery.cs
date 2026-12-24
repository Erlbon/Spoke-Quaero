using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Quaero;

public enum ServerKind { SqlServer, OdbcDriver, OdbcText, Snowflake, Databricks }

/// <summary>
/// A saved way into one database (3352A). The password is not part of it: it lives in Windows' Credential Manager
/// (3z, 3353A), and the connection text of an ODBC connection is saved without its PWD part. For Snowflake, Server is
/// the account and Database/Schema/Warehouse/Role are optional; for Databricks, Server is the host, Database the catalog,
/// and the password is the access token (3362A). BrowserSignIn is 3363A's "your browser" for those two, and 3369B's Microsoft
/// Entra ID sign-in in the browser for the SQL Server kind (Azure SQL), which the driver itself carries out. SecretsInText says
/// that the saved "password" of an ODBC text is a piece of that text ("Token={x}"), with other secrets than a single password.
/// </summary>
public sealed record ServerConnection(
    string Name, ServerKind Kind, string Server = "", string Database = "", string Driver = "", string Text = "",
    bool WindowsSignIn = true, string User = "", bool TrustCertificate = false, bool AllowChanges = false,
    string Schema = "", string Warehouse = "", string Role = "", string HttpPath = "", bool BrowserSignIn = false,
    bool CliSignIn = false, bool SecretsInText = false)
{
    private const string DefaultSqlServerDriver = "ODBC Driver 18 for SQL Server";
    private const string DefaultSnowflakeDriver = "Snowflake ODBC";
    private const string DefaultDatabricksDriver = "Databricks ODBC Driver";
    private const string SnowflakePattern = "^Snowflake";
    private const string DatabricksPattern = "^(Databricks|Simba Spark)";

    /// <summary>Where a missing maker's driver is downloaded (3360A, 3361A); null for the kinds that name no maker.</summary>
    public static string? DriverPage(ServerKind kind) => kind switch
    {
        ServerKind.Snowflake => "https://docs.snowflake.com/en/developer-guide/odbc/odbc-download",
        ServerKind.Databricks => "https://docs.databricks.com/aws/en/integrations/odbc/download",
        _ => null,
    };

    /// <summary>
    /// Every kind goes through ODBC, so nothing of Microsoft's, Snowflake's or Databricks' ships with Quaero (the SqlClient
    /// package carries a native DLL under Microsoft's own terms). "SQL Server" is the form that picks Microsoft's newest
    /// installed driver itself.
    /// </summary>
    public string ConnectionString(string? password) => Kind switch
    {
        ServerKind.SqlServer => Odbc(SqlServerDriver(InstalledDrivers()) ?? DefaultSqlServerDriver, password)
                                + (TrustCertificate ? "TrustServerCertificate=yes;" : "")
                                // a hint for servers that route reads to a replica; the real guard is ReadOnlyGuard
                                + (AllowChanges ? "" : "ApplicationIntent=ReadOnly;"),
        ServerKind.OdbcDriver => Odbc(Driver, password),
        ServerKind.Snowflake => Snowflake(password),
        ServerKind.Databricks => Databricks(password),
        _ => password == null ? Text : SecretsInText ? $"{Text.TrimEnd().TrimEnd(';')};{password}" : $"{Text.TrimEnd().TrimEnd(';')};Pwd={Braced(password)}",
    };

    // 3369C: an entry of the Snowflake CLI's connections.toml, read each time; its own settings, secrets included, go only into this text
    private string SnowflakeFromCli()
    {
        var settings = SnowflakeCli.Read(Server);
        string Get(string key) => settings.TryGetValue(key, out var value) ? value : "";
        var account = Get("account");
        if (account.Length == 0)
            throw new InvalidOperationException($"The Snowflake CLI connection \"{Server}\" has no account in {SnowflakeCli.ConfigFile()}.");
        var token = Get("token").Length > 0 ? Get("token")
            : Get("token_file_path") is { Length: > 0 } tokenFile ? File.ReadAllText(tokenFile).Trim() : "";
        var keyFile = Get("private_key_file").Length > 0 ? Get("private_key_file") : Get("private_key_path");
        return $"Driver={Braced(MakerDriver(SnowflakePattern, DefaultSnowflakeDriver))};Server={Braced(account.Contains('.') ? account : account + ".snowflakecomputing.com")};"
            + Optional("Uid", Get("user")) + Optional("Pwd", Get("password")) + Optional("Authenticator", Get("authenticator"))
            + Optional("Token", token) + Optional("PRIV_KEY_FILE", keyFile) + Optional("PRIV_KEY_FILE_PWD", Get("private_key_file_pwd"))
            + Optional("Database", Get("database")) + Optional("Schema", Get("schema"))
            + Optional("Warehouse", Get("warehouse")) + Optional("Role", Get("role"));
    }

    private string Snowflake(string? password) => CliSignIn ? SnowflakeFromCli() :
        $"Driver={Braced(MakerDriver(SnowflakePattern, DefaultSnowflakeDriver))};Server={Braced(Server.Contains('.') ? Server : Server + ".snowflakecomputing.com")};Uid={Braced(User)};"
        + (BrowserSignIn ? "Authenticator=externalbrowser;" : $"Pwd={Braced(password ?? "")};")
        + Optional("Database", Database) + Optional("Schema", Schema) + Optional("Warehouse", Warehouse) + Optional("Role", Role);

    // EnableTokenCache=0 is 3364A (a browser sign-in is not remembered); the beta driver documents it, the 2.x driver's docs do not say
    private string Databricks(string? password) =>
        $"Driver={Braced(MakerDriver(DatabricksPattern, DefaultDatabricksDriver))};Host={Braced(Server)};Port=443;HTTPPath={Braced(HttpPath)};SSL=1;ThriftTransport=2;"
        // with CliSignIn the "password" is the OAuth token the Databricks CLI gave (3369C), passed through
        + (CliSignIn ? $"AuthMech=11;Auth_Flow=0;Auth_AccessToken={Braced(password ?? "")};"
            : BrowserSignIn ? "AuthMech=11;Auth_Flow=2;EnableTokenCache=0;"
            : $"AuthMech=3;Uid=token;Pwd={Braced(password ?? "")};")
        + Optional("Catalog", Database) + Optional("Schema", Schema);

    private static string Optional(string key, string value) => value.Length > 0 ? $"{key}={Braced(value)};" : "";

    /// <summary>The first installed driver whose name matches, else the maker's usual name (so the missing-driver message can name it).</summary>
    private static string MakerDriver(string pattern, string fallback) =>
        InstalledDrivers().FirstOrDefault(d => Regex.IsMatch(d, pattern, RegexOptions.IgnoreCase)) ?? fallback;

    public static bool MakerDriverInstalled(ServerKind kind) =>
        InstalledDrivers().Any(d => Regex.IsMatch(d, kind == ServerKind.Snowflake ? SnowflakePattern : DatabricksPattern, RegexOptions.IgnoreCase));

    private string Odbc(string driver, string? password) =>
        $"Driver={Braced(driver)};Server={Braced(Server)};"
        + (Database.Length > 0 ? $"Database={Braced(Database)};" : "")
        + (BrowserSignIn ? $"Authentication=ActiveDirectoryInteractive;Uid={Braced(User)};"
            : WindowsSignIn ? "Trusted_Connection=yes;"
            : $"Uid={Braced(User)};Pwd={Braced(password ?? "")};");

    /// <summary>Microsoft's newest "ODBC Driver N for SQL Server" among the installed drivers, if any.</summary>
    public static string? SqlServerDriver(IEnumerable<string> installed) =>
        installed.Select(d => (Name: d, Match: Regex.Match(d, @"^ODBC Driver (\d+) for SQL Server$")))
            .Where(d => d.Match.Success)
            .OrderByDescending(d => int.Parse(d.Match.Groups[1].Value))
            .Select(d => d.Name)
            .FirstOrDefault();

    private static string Braced(string value) => "{" + value.Replace("}", "}}") + "}";

    private string TextDriver => Regex.Match(Text, @"(?i)\bdriver\s*=\s*\{?([^;}]+)").Groups[1].Value.Trim();

    /// <summary>
    /// A name as that server wants it quoted (3734): brackets for SQL Server, backticks for Databricks and for a MySQL or MariaDB
    /// driver, double quotes otherwise, and for no server (DuckDB).
    /// </summary>
    public static string QuoteName(ServerConnection? server, string name)
    {
        var backtick = server is { Kind: ServerKind.Databricks }
                       || (server is { Kind: ServerKind.OdbcDriver or ServerKind.OdbcText }
                           && Regex.IsMatch(server.Kind == ServerKind.OdbcText ? server.TextDriver : server.Driver, "MySQL|MariaDB", RegexOptions.IgnoreCase));
        var (open, close) = server?.Kind == ServerKind.SqlServer ? ('[', ']') : backtick ? ('`', '`') : ('"', '"');
        return $"{open}{name.Replace(close.ToString(), close.ToString() + close)}{close}";
    }

    /// <summary>Opens the connection; a missing ODBC driver is named with what to do, not left to the driver's own error.</summary>
    public DbConnection Open(string? password)
    {
        var driver = Kind switch
        {
            ServerKind.SqlServer => SqlServerDriver(InstalledDrivers()) ?? DefaultSqlServerDriver,
            ServerKind.OdbcDriver => Driver,
            ServerKind.Snowflake => MakerDriver(SnowflakePattern, DefaultSnowflakeDriver),
            ServerKind.Databricks => MakerDriver(DatabricksPattern, DefaultDatabricksDriver),
            _ => TextDriver,
        };
        if (driver.Length > 0 && !InstalledDrivers().Contains(driver, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The ODBC driver \"{driver}\" is not installed. Quaero is a 64-bit program, so only 64-bit drivers count; install the maker's 64-bit driver"
                + (DriverPage(Kind) is { } page ? $" ({page})" : "") + " and try again.");

        if (CliSignIn && Kind == ServerKind.Databricks) password = DatabricksCli.Token(Server);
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

    /// <summary>3373A: a table's columns with their type names, in table order, from the driver's own column list.</summary>
    public static IReadOnlyList<(string Name, string Type)> Columns(DbConnection connection, string table)
    {
        var dot = table.IndexOf('.');
        var schema = dot < 0 ? null : table[..dot];
        var name = dot < 0 ? table : table[(dot + 1)..];
        var columns = connection.GetSchema("Columns", new[] { null, schema, name, null });
        var typeColumn = columns.Columns.Contains("TYPE_NAME") ? "TYPE_NAME" : "DATA_TYPE";
        return columns.Rows.Cast<DataRow>()
            .OrderBy(r => Convert.ToInt32(r["ORDINAL_POSITION"]))
            .Select(r => ((string)r["COLUMN_NAME"], Convert.ToString(r[typeColumn]) ?? ""))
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
        // SQL Server needs no semicolon between two statements, so these can follow a select too
        "dbcc", "deny", "restore", "shutdown", "kill", "reconfigure", "writetext", "updatetext",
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
            else if (ch is '\'' or '"' or '`' or '[')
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
