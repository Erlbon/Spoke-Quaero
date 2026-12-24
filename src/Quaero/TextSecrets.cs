using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Quaero;

/// <summary>
/// The passwords, tokens and other secrets in an ODBC connection text. They belong in the Credential Manager, not in
/// connections.json.
/// </summary>
public static class TextSecrets
{
    // one setting of the text; a value in braces can hold a semicolon
    private static readonly Regex Setting = new(@"[^=;]*(?:=\s*(?:\{(?:[^}]|\}\})*\}[^;]*|[^;]*))?", RegexOptions.Compiled);
    private static readonly Regex SecretName = new(@"(?i)(?:pwd|password|passphrase|passcode|secret|token|api_?key)$", RegexOptions.Compiled);

    /// <summary>The text without its secrets, and each secret as it was written ("Token={x}"). A text without secrets comes back unchanged.</summary>
    public static (string Text, IReadOnlyList<string> Secrets) Split(string text)
    {
        var settings = Setting.Matches(text).Select(m => m.Value).Where(s => s.Trim().Length > 0).ToList();
        var secrets = settings.Where(s => Value(s).Length > 0 && SecretName.IsMatch(Name(s))).Select(s => s.Trim()).ToList();
        return secrets.Count == 0 ? (text, secrets) : (string.Join(";", settings.Where(s => !secrets.Contains(s.Trim()))).Trim(), secrets);
    }

    /// <summary>The password itself when it is the only secret, else null.</summary>
    public static string? OnlyPassword(IReadOnlyList<string> secrets)
    {
        if (secrets.Count != 1 || Name(secrets[0]).ToLowerInvariant() is not ("pwd" or "password")) return null;
        var value = Value(secrets[0]);
        return value.StartsWith('{') && value.EndsWith('}') ? value[1..^1].Replace("}}", "}") : value;
    }

    private static string Name(string setting) => setting.Split('=')[0].Trim();

    private static string Value(string setting) => setting.IndexOf('=') is >= 0 and var at ? setting[(at + 1)..].Trim() : "";
}
