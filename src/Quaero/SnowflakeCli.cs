using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Quaero;

/// <summary>
/// 3369C, Snowflake part: a connection the user already has in the Snowflake CLI's connections.toml. Snowflake's CLI has no
/// command that gives a token the ODBC driver takes, so Quaero reads the chosen entry each time it connects and builds the
/// usual connection text from it. Nothing is copied: not the password, not a token. The file is found as the ODBC driver
/// 4.x finds it (Snowflake's ODBC documentation): $SNOWFLAKE_HOME, else ~/.snowflake when that folder exists, else
/// %LOCALAPPDATA%\snowflake.
/// </summary>
public static class SnowflakeCli
{
    public const string DownloadPage = "https://github.com/snowflakedb/snowflake-cli/releases";

    public static string ConfigFile()
    {
        var home = Environment.GetEnvironmentVariable("SNOWFLAKE_HOME");
        var folder = !string.IsNullOrEmpty(home) && Directory.Exists(home) ? home
            : Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".snowflake"))
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".snowflake")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "snowflake");
        return Path.Combine(folder, "connections.toml");
    }

    /// <summary>The connections in the file, in file order; none when the file is missing.</summary>
    public static IReadOnlyList<string> Names() =>
        File.Exists(ConfigFile()) ? Parse(File.ReadAllText(ConfigFile())).Keys.ToList() : new List<string>();

    /// <summary>The named connection's settings, keys in lower case.</summary>
    public static IReadOnlyDictionary<string, string> Read(string name)
    {
        var file = ConfigFile();
        if (!File.Exists(file))
            throw new InvalidOperationException($"No Snowflake CLI connections file was found ({file}). Set up a connection with the Snowflake CLI first ({DownloadPage}).");
        return Parse(File.ReadAllText(file)).TryGetValue(name, out var settings)
            ? settings
            : throw new InvalidOperationException($"The Snowflake CLI connection \"{name}\" is not in {file}.");
    }

    /// <summary>A flat reading of the TOML a connections file holds: [name] tables of key = 'value' or "value" lines.</summary>
    public static Dictionary<string, Dictionary<string, string>> Parse(string toml)
    {
        var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in toml.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (Regex.Match(line, @"^\[\s*(?:""([^""]+)""|([^\]]+?))\s*\]\s*(?:#.*)?$") is { Success: true } table)
            {
                current = all[table.Groups[1].Success ? table.Groups[1].Value : table.Groups[2].Value] = new(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            if (current == null || Regex.Match(line, @"^([A-Za-z0-9_.-]+)\s*=\s*(?:'([^']*)'|""((?:[^""\\]|\\.)*)""|([^#\s]+))") is not { Success: true } pair) continue;
            current[pair.Groups[1].Value.ToLowerInvariant()] =
                pair.Groups[2].Success ? pair.Groups[2].Value
                : pair.Groups[3].Success ? Regex.Replace(pair.Groups[3].Value, @"\\(.)", "$1")
                : pair.Groups[4].Value;
        }
        return all;
    }
}
