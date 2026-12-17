using System;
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

    public ServerConnection? Connection { get; private set; }

    /// <summary>What was typed in the password box; empty keeps the password already saved.</summary>
    public string Password => PasswordBox.Password;

    public ConnectionDialog(ServerConnection? existing, string? savedPassword)
    {
        InitializeComponent();
        _savedPassword = savedPassword;
        KindBox.ItemsSource = new[] { "SQL Server", "ODBC driver", "ODBC connection text" };
        SignInBox.ItemsSource = new[] { "Windows account", "User name and password" };
        DriverBox.ItemsSource = ServerConnection.InstalledDrivers();
        if (existing == null)
        {
            Title = "New connection";
            KindBox.SelectedIndex = 0;
            SignInBox.SelectedIndex = 0;
        }
        else
        {
            Title = "Edit connection";
            NameBox.Text = existing.Name;
            NameBox.IsReadOnly = true;
            KindBox.SelectedIndex = (int)existing.Kind;
            ServerBox.Text = existing.Server;
            DatabaseBox.Text = existing.Database;
            DriverBox.Text = existing.Driver;
            TextBox.Text = existing.Text;
            SignInBox.SelectedIndex = existing.WindowsSignIn ? 0 : 1;
            UserBox.Text = existing.User;
            TrustBox.IsChecked = existing.TrustCertificate;
            ChangesBox.IsChecked = existing.AllowChanges;
        }
    }

    private void OnChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded && KindBox.SelectedIndex < 0) return;
        var kind = (ServerKind)Math.Max(0, KindBox.SelectedIndex);
        var text = kind == ServerKind.OdbcText;
        var login = SignInBox.SelectedIndex == 1;
        DriverRow.Visibility = kind == ServerKind.OdbcDriver ? Visibility.Visible : Visibility.Collapsed;
        ServerRow.Visibility = DatabaseRow.Visibility = text ? Visibility.Collapsed : Visibility.Visible;
        TextRow.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
        SignInRow.Visibility = text ? Visibility.Collapsed : Visibility.Visible;
        UserRow.Visibility = PasswordRow.Visibility = !text && login ? Visibility.Visible : Visibility.Collapsed;
        TrustBox.Visibility = kind == ServerKind.SqlServer ? Visibility.Visible : Visibility.Collapsed;
    }

    private ServerConnection Build() => new(
        NameBox.Text.Trim(), (ServerKind)KindBox.SelectedIndex, ServerBox.Text.Trim(), DatabaseBox.Text.Trim(),
        DriverBox.Text.Trim(), TextBox.Text.Trim(), SignInBox.SelectedIndex == 0, UserBox.Text.Trim(),
        TrustBox.IsChecked == true, ChangesBox.IsChecked == true);

    private string? EffectivePassword => Password.Length > 0 ? Password : _savedPassword;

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
            : connection.Kind != ServerKind.OdbcText && connection.Server.Length == 0 ? "the server"
            : connection.Kind == ServerKind.OdbcDriver && connection.Driver.Length == 0 ? "the ODBC driver"
            : null;
        if (missing != null)
        {
            Show($"Give {missing}.", true);
            return;
        }
        Connection = connection;
        DialogResult = true;
    }

    private void Show(string text, bool error)
    {
        Message.Foreground = error ? new SolidColorBrush(Color.FromRgb(0xA3, 0x1F, 0x1F)) : Brushes.Black;
        Message.Text = text;
    }
}
