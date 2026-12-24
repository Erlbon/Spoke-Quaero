using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Quaero;

/// <summary>
/// 3353A: the saved connections in a small file, everything but the password; the password in Windows' Credential
/// Manager, never in the file (3z). The secrets in an ODBC connection text are moved there too.
/// </summary>
public sealed class ConnectionStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly string _path;

    public ConnectionStore(string path) => _path = path;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spoke-Quaero", "connections.json");

    private string? _notice;

    /// <summary>
    /// The saved connections. A damaged file is moved aside (connections.json.bad) so the next Save does not overwrite it, and
    /// an unreadable one is left alone; either way Quaero starts with none and TakeNotice says why, once.
    /// </summary>
    public List<ServerConnection> Load()
    {
        if (!File.Exists(_path)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<ServerConnection>>(File.ReadAllText(_path), Json) ?? new();
        }
        catch (JsonException)
        {
            File.Move(_path, _path + ".bad", overwrite: true);
            _notice = $"The saved connections file was damaged. It was kept as {_path}.bad and Quaero starts without connections.";
            return new();
        }
        catch (IOException ex)
        {
            _notice = $"The saved connections could not be read ({ex.Message}). Quaero starts without them; the file is left as it is.";
            return new();
        }
    }

    public string? TakeNotice()
    {
        var notice = _notice;
        _notice = null;
        return notice;
    }

    // written beside the file and moved over it, so a crash in the middle never leaves a half-written connections.json
    private void Write(IEnumerable<ServerConnection> connections)
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(connections, Json));
        File.Move(temp, _path, overwrite: true);
    }

    /// <summary>
    /// Adds or replaces the connection of that name. An empty password keeps the one already saved, but a new connection
    /// never takes over a name in use or a password left under its name: that password belongs to another server.
    /// </summary>
    public void Save(ServerConnection connection, string? password, bool isNew = false)
    {
        if (isNew && Load().Any(c => c.Name.Equals(connection.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"There is already a connection named {connection.Name}.");
        var old = isNew ? null : Load().FirstOrDefault(c => c.Name.Equals(connection.Name, StringComparison.OrdinalIgnoreCase));
        var (text, secrets) = connection.Kind == ServerKind.OdbcText ? TextSecrets.Split(connection.Text) : (connection.Text, Array.Empty<string>());
        if (secrets.Count > 0)
        {
            // an older Quaero kept a token in the text and only the password apart: that password still belongs to it
            if (old is { Kind: ServerKind.OdbcText, SecretsInText: false } && TextSecrets.Split(old.Text).Secrets.Count > 0
                && TextSecrets.OnlyPassword(secrets) == null && !secrets.Any(IsPassword) && Password(old.Name) is { Length: > 0 } saved)
                secrets = secrets.Append("Pwd={" + saved.Replace("}", "}}") + "}").ToList();
            password = TextSecrets.OnlyPassword(secrets) ?? string.Join(";", secrets);
            connection = connection with { Text = text, SecretsInText = TextSecrets.OnlyPassword(secrets) == null };
        }
        else
        {
            connection = connection with { SecretsInText = connection.Kind == ServerKind.OdbcText && old?.SecretsInText == true };
        }
        if (isNew || (old?.SecretsInText == true && !connection.SecretsInText)) CredentialManager.Delete(Target(connection.Name));
        // first the secret, then the file: if Windows refuses the secret, the connection stays as it was
        if (!string.IsNullOrEmpty(password)) CredentialManager.Write(Target(connection.Name), password);
        var all = Load().Where(c => !c.Name.Equals(connection.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        all.Add(connection);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        Write(all.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase));
    }

    private static bool IsPassword(string secret) => TextSecrets.OnlyPassword(new[] { secret }) != null;

    public void Remove(string name)
    {
        Write(Load().Where(c => !c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        CredentialManager.Delete(Target(name));
    }

    public string? Password(string name) => CredentialManager.Read(Target(name));

    private static string Target(string name) => "Spoke-Quaero/" + name;
}

internal static class CredentialManager
{
    private const int Generic = 1;
    private const int PersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref Credential credential, int flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    public static void Write(string target, string secret)
    {
        var blob = System.Text.Encoding.Unicode.GetBytes(secret);
        var handle = Marshal.AllocHGlobal(blob.Length);
        try
        {
            Marshal.Copy(blob, 0, handle, blob.Length);
            var credential = new Credential
            {
                Type = Generic, TargetName = target, CredentialBlobSize = blob.Length, CredentialBlob = handle,
                Persist = PersistLocalMachine, UserName = "Quaero",
            };
            if (!CredWriteW(ref credential, 0)) throw new InvalidOperationException($"Windows would not keep the password (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Marshal.FreeHGlobal(handle);
        }
    }

    public static string? Read(string target)
    {
        if (!CredReadW(target, Generic, 0, out var pointer)) return null;
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            return Marshal.PtrToStringUni(credential.CredentialBlob, credential.CredentialBlobSize / 2);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public static void Delete(string target) => CredDeleteW(target, Generic, 0);
}
