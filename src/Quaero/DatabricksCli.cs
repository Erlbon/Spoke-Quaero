using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Quaero;

/// <summary>
/// 3369C: a Databricks sign-in taken from the user's Databricks CLI. `databricks auth token HOST` prints the OAuth token the
/// CLI keeps fresh after `databricks auth login` (JSON with access_token); the ODBC driver takes it as a token pass-through.
/// Quaero asks each time it connects and keeps the token nowhere.
/// </summary>
public static class DatabricksCli
{
    public const string DownloadPage = "https://docs.databricks.com/aws/en/dev-tools/cli/install";

    /// <summary>The CLI on the PATH, or null.</summary>
    public static string? Find()
    {
        var extensions = new[] { ".exe", ".cmd", ".bat" };
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => extensions.Select(ext => Path.Combine(dir.Trim(), "databricks" + ext)))
            .FirstOrDefault(File.Exists);
    }

    public static string Token(string host, string? executable = null, int timeoutSeconds = 60)
    {
        executable ??= Find() ?? throw new InvalidOperationException(
            $"The Databricks CLI is not installed or not on the PATH. Install it ({DownloadPage}), sign in with \"databricks auth login --host {Url(host)}\", and try again.");
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        start.ArgumentList.Add("auth");
        start.ArgumentList.Add("token");
        start.ArgumentList.Add(Url(host));
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"The Databricks CLI could not be started ({ex.Message}).", ex);
        }
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(timeoutSeconds)))
        {
            process.Kill(true);
            throw new InvalidOperationException($"The Databricks CLI did not answer within {timeoutSeconds} seconds.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"The Databricks CLI gave no token: {error.Result.Trim().ReplaceLineEndings(" ")} Sign in with \"databricks auth login --host {Url(host)}\" and try again.");
        return Parse(output.Result);
    }

    public static string Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } value) return value;
        }
        catch (JsonException)
        {
        }
        throw new InvalidOperationException("The Databricks CLI answered, but not with a token (no access_token in its output).");
    }

    private static string Url(string host) => host.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? host : "https://" + host;
}
