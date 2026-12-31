using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Quaero;

public partial class ConnectionDialog : Window
{
    private readonly string? _savedPassword;
    private readonly bool _savedSecretsInText;
    private readonly IReadOnlyCollection<string> _usedNames;

    public ServerConnection? Connection { get; private set; }

    /// <summary>What was typed in the password box; empty keeps the password already saved.</summary>
    public string Password => PasswordBox.Password;

    /// <param name="usedNames">The names a new connection cannot have.</param>
    public ConnectionDialog(ServerConnection? existing, string? savedPassword, IReadOnlyCollection<string> usedNames)
    {
        InitializeComponent();
        _usedNames = usedNames;
        _savedPassword = savedPassword;
        _savedSecretsInText = existing?.SecretsInText == true;
        KindBox.ItemsSource = new[] { "SQL Server", "ODBC driver", "ODBC connection text", "Snowflake", "Databricks" };
        DriverBox.ItemsSource = ServerConnection.InstalledDrivers();
        if (existing == null)
        {
            Title = "New connection";
            KindBox.SelectedIndex = 0;
            return;
        }
        Title = "Edit connection";
        KindBox.SelectedIndex = (int)existing.Kind;
        NameBox.Text = existing.Name;
        NameBox.IsReadOnly = true;
        ServerBox.Text = existing.Server;
        HttpPathBox.Text = existing.HttpPath;
        DatabaseBox.Text = existing.Database;
        SchemaBox.Text = existing.Schema;
        WarehouseBox.Text = existing.Warehouse;
        RoleBox.Text = existing.Role;
        DriverBox.Text = existing.Driver;
        TextBox.Text = existing.Text;
        SignInBox.SelectedIndex = SignInIndex(existing);
        UserBox.Text = existing.User;
        TrustBox.IsChecked = existing.TrustCertificate;
        ChangesBox.IsChecked = existing.AllowChanges;
    }

    private static bool IsMaker(ServerKind kind) => kind is ServerKind.Snowflake or ServerKind.Databricks;

    private static string[] SignInChoices(ServerKind kind) => kind switch
    {
        ServerKind.Snowflake => new[] { "User name and password", "Your browser", "Snowflake CLI connection" },
        ServerKind.Databricks => new[] { "Access token", "Your browser", "Databricks CLI sign-in" },
        ServerKind.SqlServer => new[] { "Windows account", "User name and password", "Microsoft Entra ID (browser)" },
        _ => new[] { "Windows account", "User name and password" },
    };

    private static int SignInIndex(ServerConnection c) =>
        c.CliSignIn ? 2 : IsMaker(c.Kind) ? (c.BrowserSignIn ? 1 : 0) : c.BrowserSignIn ? 2 : c.WindowsSignIn ? 0 : 1;

    /// <summary>The box's choice read as what it means: a sign-in in the browser, one through the Databricks CLI, or a typed secret (password or token).</summary>
    private (bool Browser, bool Secret, bool Cli) SignInMeaning()
    {
        var kind = (ServerKind)KindBox.SelectedIndex;
        var index = SignInBox.SelectedIndex;
        return IsMaker(kind) ? (index == 1, index == 0, index == 2) : (index == 2, index == 1, false);
    }

    private void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (KindBox.SelectedIndex < 0) return;
        SignInBox.ItemsSource = SignInChoices((ServerKind)KindBox.SelectedIndex);
        SignInBox.SelectedIndex = 0;
        UpdateFields();
    }

    private void OnChanged(object sender, SelectionChangedEventArgs e) => UpdateFields();

    private void UpdateFields()
    {
        if (KindBox.SelectedIndex < 0 || SignInBox.SelectedIndex < 0) return;
        var kind = (ServerKind)KindBox.SelectedIndex;
        var (browser, secret, cli) = SignInMeaning();
        var text = kind == ServerKind.OdbcText;
        var snowflake = kind == ServerKind.Snowflake;
        var databricks = kind == ServerKind.Databricks;
        DriverRow.Visibility = Show(kind == ServerKind.OdbcDriver);
        ServerRow.Visibility = DatabaseRow.Visibility = Show(!text);
        var snowflakeCli = snowflake && cli;
        ServerLabel.Text = snowflakeCli ? "CLI connection" : snowflake ? "Account" : databricks ? "Host" : "Server";
        DatabaseLabel.Text = databricks ? "Catalog" : "Database";
        // a Snowflake CLI connection brings its own account, user, database, schema, warehouse and role
        DatabaseRow.Visibility = Show(!text && !snowflakeCli);
        HttpPathRow.Visibility = Show(databricks);
        SchemaRow.Visibility = Show(IsMaker(kind) && !snowflakeCli);
        WarehouseRow.Visibility = RoleRow.Visibility = Show(snowflake && !snowflakeCli);
        TextRow.Visibility = Show(text);
        SignInRow.Visibility = Show(!text);
        // a browser sign-in needs no password; a Snowflake login name is needed either way, a Databricks one never
        UserRow.Visibility = Show((snowflake && !cli) || (!text && !databricks && !snowflake && (secret || browser)));
        PasswordRow.Visibility = Show(!text && secret);
        PasswordLabel.Text = databricks ? "Access token" : "Password";
        TrustBox.Visibility = Show(kind == ServerKind.SqlServer);
        Note.Text = snowflakeCli ? "Give the name of a connection in the Snowflake CLI's connections.toml"
              + (SnowflakeCli.Names() is { Count: > 0 } names ? $" ({string.Join(", ", names)})" : "")
              + ". Quaero reads it each time it connects and copies nothing."
            : cli ? "Quaero asks your Databricks CLI for a token each time it connects, and keeps none. Sign in to the CLI first: databricks auth login --host <this host>."
            : !browser ? ""
            : "A browser window opens when you connect. "
              + (snowflake ? "Snowflake's driver may remember the sign-in on its own; Quaero found no setting to stop that."
                : databricks ? "Quaero asks the driver not to remember the sign-in."
                : "Use your Microsoft Entra ID account name as the user name.");
        Note.Visibility = Show(Note.Text.Length > 0);
        var needCli = cli && CliMissing(kind);
        DriverPageButton.Content = needCli ? (snowflake ? "Get the Snowflake CLI..." : "Get the Databricks CLI...") : "Get the driver...";
        DriverPageButton.Visibility = Show(needCli || (IsMaker(kind) && !ServerConnection.MakerDriverInstalled(kind)));
    }

    /// <summary>Databricks: the CLI program; Snowflake: its connections.toml (what Quaero reads).</summary>
    private static bool CliMissing(ServerKind kind) =>
        kind == ServerKind.Snowflake ? !System.IO.File.Exists(SnowflakeCli.ConfigFile()) : DatabricksCli.Find() == null;

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void OnDriverPage(object sender, RoutedEventArgs e)
    {
        var kind = (ServerKind)KindBox.SelectedIndex;
        var page = SignInMeaning().Cli && CliMissing(kind)
            ? (kind == ServerKind.Snowflake ? SnowflakeCli.DownloadPage : DatabricksCli.DownloadPage)
            : ServerConnection.DriverPage(kind);
        if (page != null) Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
    }

    private ServerConnection Build()
    {
        var kind = (ServerKind)KindBox.SelectedIndex;
        var (browser, secret, cli) = SignInMeaning();
        return new(
            NameBox.Text.Trim(), kind, ServerBox.Text.Trim(), DatabaseBox.Text.Trim(),
            DriverBox.Text.Trim(), TextBox.Text.Trim(), !IsMaker(kind) && !browser && !secret, UserBox.Text.Trim(),
            TrustBox.IsChecked == true, ChangesBox.IsChecked == true,
            SchemaBox.Text.Trim(), WarehouseBox.Text.Trim(), RoleBox.Text.Trim(), HttpPathBox.Text.Trim(), browser, cli,
            kind == ServerKind.OdbcText && _savedSecretsInText);
    }

    // secrets that are a piece of a connection text mean nothing to another kind of connection
    private string? EffectivePassword => Password.Length > 0 ? Password
        : _savedSecretsInText && KindBox.SelectedIndex != (int)ServerKind.OdbcText ? null : _savedPassword;

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        var connection = Build();
        var password = EffectivePassword;
        TestButton.IsEnabled = false;
        Show("Connecting...", false);
        try
        {
            var watch = Stopwatch.StartNew();
            await Task.Run(() => connection.Open(password).Dispose());
            Show($"Connected, {watch.ElapsedMilliseconds} ms", false);
        }
        catch (Exception ex)
        {
            Show(ex.Message.ReplaceLineEndings(" "), true);
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var connection = Build();
        var missing = connection.Name.Length == 0 ? "a name"
            : connection.Kind == ServerKind.OdbcText && connection.Text.Length == 0 ? "the connection text"
            : connection.Kind != ServerKind.OdbcText && connection.Server.Length == 0
                ? connection.Kind switch { ServerKind.Snowflake => connection.CliSignIn ? "the CLI connection's name" : "the account", ServerKind.Databricks => "the host", _ => "the server" }
            : connection.Kind == ServerKind.Databricks && connection.HttpPath.Length == 0 ? "the HTTP path"
            : (connection.Kind == ServerKind.Snowflake && !connection.CliSignIn || connection.BrowserSignIn && connection.Kind == ServerKind.SqlServer) && connection.User.Length == 0 ? "the user name"
            : connection.Kind == ServerKind.OdbcDriver && connection.Driver.Length == 0 ? "the ODBC driver"
            : null;
        if (missing != null)
        {
            Show($"Give {missing}.", true);
            return;
        }
        if (_usedNames.Contains(connection.Name, StringComparer.OrdinalIgnoreCase))
        {
            Show($"There is already a connection named {connection.Name}. Give another name.", true);
            return;
        }
        Connection = connection;
        DialogResult = true;
    }

    private void Show(string text, bool error)
    {
        Message.SetResourceReference(TextBlock.ForegroundProperty, error ? "RodaBarBatteryLow" : "RodaBarText");
        Message.Text = text;
    }
}
