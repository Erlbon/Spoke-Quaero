using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Quaero;

public partial class MainWindow : Window
{
    public static readonly RoutedCommand RunCommand = new();

    private static readonly (char Char, string Label)[] Separators =
        { (';', "; semicolon"), (',', ", comma"), ('\t', "Tab"), ('|', "| bar") };

    private const string LoadingMarker = "Loading...";
    private const string FilesTarget = "Files and kept results";

    private readonly QueryEngine _engine = new();
    private readonly ConnectionStore _store = new(ConnectionStore.DefaultPath);
    private List<ServerConnection> _servers = new();
    private CancellationTokenSource? _cancel;
    private bool _busy;
    private char _decimalSign = '.';

    public MainWindow(string[] files)
    {
        InitializeComponent();
        SeparatorBox.ItemsSource = Separators.Select(s => s.Label).ToList();
        SeparatorBox.SelectedIndex = 0;
        ReloadServers();
        Closed += (_, _) => _engine.Dispose();
        Loaded += (_, _) => OpenFiles(files);
    }

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "CSV and Excel files (*.csv;*.tsv;*.txt;*.xlsx)|*.csv;*.tsv;*.txt;*.xlsx|All files (*.*)|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true) OpenFiles(dialog.FileNames);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) OpenFiles(files);
    }

    /// <summary>Opens the files; with an empty SQL box the first one is shown at once, so a file opens to its rows.</summary>
    private void OpenFiles(string[] files)
    {
        if (_busy || files.Length == 0) return;
        CsvSource? first = null;
        foreach (var file in files)
        {
            try
            {
                first ??= _engine.OpenFile(file)[0];
            }
            catch (Exception ex)
            {
                ShowError($"{Path.GetFileName(file)} could not be opened: {ex.Message}");
                return;
            }
        }
        SourceList.ItemsSource = null;
        SourceList.ItemsSource = _engine.Sources;
        if (first != null && string.IsNullOrWhiteSpace(SqlBox.Text))
        {
            SqlBox.Text = $"select * from {first.Name}";
            _ = RunAsync();
        }
    }

    private void OnSourceDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SourceList.SelectedItem is CsvSource source) SqlBox.SelectedText = source.Name;
    }

    private void OnRun(object sender, ExecutedRoutedEventArgs e) => _ = RunAsync();

    private async Task RunAsync()
    {
        var sql = SqlBox.SelectedText.Length > 0 ? SqlBox.SelectedText : SqlBox.Text;
        if (_busy || string.IsNullOrWhiteSpace(sql)) return;
        var server = TargetBox.SelectedIndex > 0 ? _servers[TargetBox.SelectedIndex - 1] : null;
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        SetBusy(true, "Running...");
        CancelButton.Visibility = server == null ? Visibility.Collapsed : Visibility.Visible;
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        try
        {
            QueryResult result;
            if (server == null)
            {
                result = await Task.Run(() => _engine.Run(sql));
            }
            else
            {
                var password = _store.Password(server.Name);
                var watch = Stopwatch.StartNew();
                result = await Task.Run(() => _engine.RunServer(server, password, sql, cancel.Token, rows =>
                    Dispatcher.BeginInvoke(() => Status.Text = $"Fetching from {server.Name}: {rows:N0} rows, {watch.Elapsed.TotalSeconds:0} s")));
            }
            ShowResult(result);
            var sep = _engine.SeparatorFor(sql);
            var index = Array.FindIndex(Separators, s => s.Char == sep);
            SeparatorBox.SelectedIndex = index >= 0 ? index : 0;
            _decimalSign = _engine.DecimalSignFor(sql);
        }
        catch (Exception ex)
        {
            ShowError(cancel.IsCancellationRequested ? "Cancelled." : ex.Message);
        }
        finally
        {
            CancelButton.Visibility = Visibility.Collapsed;
            _cancel = null;
            SetBusy(false, null);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void ReloadServers()
    {
        _servers = _store.Load();
        var selected = TargetBox.SelectedItem as string;
        TargetBox.ItemsSource = new[] { FilesTarget }.Concat(_servers.Select(s => s.Name)).ToList();
        TargetBox.SelectedItem = selected != null && TargetBox.Items.Contains(selected) ? selected : FilesTarget;

        ServerTree.Items.Clear();
        foreach (var server in _servers)
        {
            var node = new TreeViewItem { Header = server.Name, Tag = server, Items = { LoadingMarker } };
            var menu = new ContextMenu();
            var edit = new MenuItem { Header = "Edit..." };
            edit.Click += (_, _) => EditConnection(server);
            var remove = new MenuItem { Header = "Remove" };
            remove.Click += (_, _) =>
            {
                _store.Remove(server.Name);
                ReloadServers();
            };
            menu.Items.Add(edit);
            menu.Items.Add(remove);
            node.ContextMenu = menu;
            ServerTree.Items.Add(node);
        }
        if (_engine.KeptTables.Count > 0)
        {
            var kept = new TreeViewItem { Header = "Kept results", IsExpanded = true };
            foreach (var name in _engine.KeptTables) kept.Items.Add(new TreeViewItem { Header = name, Tag = name });
            ServerTree.Items.Add(kept);
        }
    }

    private void OnNewConnection(object sender, RoutedEventArgs e) => EditConnection(null);

    private void EditConnection(ServerConnection? existing)
    {
        var dialog = new ConnectionDialog(existing, existing == null ? null : _store.Password(existing.Name)) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Connection == null) return;
        try
        {
            _store.Save(dialog.Connection, dialog.Password);
        }
        catch (Exception ex)
        {
            ShowError($"The connection could not be saved: {ex.Message}");
            return;
        }
        ReloadServers();
    }

    private async void OnTreeExpanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TreeViewItem { Tag: ServerConnection server } node
            || node.Items.Count != 1 || node.Items[0] as string != LoadingMarker) return;
        var password = _store.Password(server.Name);
        try
        {
            var tables = await Task.Run(() =>
            {
                using var connection = server.Open(password);
                return ServerConnection.Tables(connection);
            });
            node.Items.Clear();
            foreach (var table in tables) node.Items.Add(new TreeViewItem { Header = table, Tag = table });
        }
        catch (Exception ex)
        {
            ShowError($"{server.Name}: {ex.Message}");
            node.IsExpanded = false;
        }
    }

    private void OnTreeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ServerTree.SelectedItem is not TreeViewItem node) return;
        if (node.Tag is ServerConnection server)
        {
            TargetBox.SelectedItem = server.Name;
        }
        else if (node.Tag is string table)
        {
            TargetBox.SelectedItem = (node.Parent as TreeViewItem)?.Tag is ServerConnection owner ? owner.Name : FilesTarget;
            SqlBox.SelectedText = table;
        }
        e.Handled = true;
    }

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        var name = AskName("result");
        if (name == null) return;
        _engine.KeepResult(name);
        ReloadServers();
    }

    private string? AskName(string suggestion)
    {
        var box = new TextBox { Text = suggestion, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(2) };
        var buttonStyle = (Style)Resources[typeof(Button)];
        var ok = new Button { Content = "Keep", IsDefault = true, Style = buttonStyle, Padding = new Thickness(14, 2, 14, 2) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Style = buttonStyle, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok, cancel } };
        var window = new Window
        {
            Title = "Keep as table", Width = 300, SizeToContent = SizeToContent.Height, Owner = this, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE6, 0xEA)),
            FontFamily = FontFamily, FontSize = FontSize,
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Children = { new TextBlock { Text = "Table name", Margin = new Thickness(0, 0, 0, 4) }, box, buttons },
            },
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) => box.SelectAll();
        return window.ShowDialog() == true && box.Text.Trim().Length > 0 ? box.Text.Trim() : null;
    }

    private void ShowResult(QueryResult result)
    {
        for (var i = 0; i < result.Columns.Count; i++)
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = result.Columns[i].Replace("_", "__"),
                Binding = new Binding($"[{i}]"),
            });
        Grid.ItemsSource = new RowPages(result.RowCount, _engine.GetRows);
        ExportButton.IsEnabled = KeepButton.IsEnabled = result.Columns.Count > 0;
        Status.Foreground = Brushes.Black;
        Status.Text = result.Columns.Count == 0
            ? $"Done · {result.Elapsed.TotalSeconds:0.00} s"
            : $"{result.RowCount:N0} {(result.RowCount == 1 ? "row" : "rows")} · {result.Elapsed.TotalSeconds:0.00} s";
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "CSV file (*.csv)|*.csv|Excel workbook (*.xlsx)|*.xlsx",
            FileName = "result",
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        var sep = Separators[Math.Max(0, SeparatorBox.SelectedIndex)].Char;
        var xlsx = path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);
        var text = Status.Text;
        SetBusy(true, "Exporting...");
        try
        {
            await Task.Run(() =>
            {
                if (xlsx) _engine.ExportXlsx(path);
                else _engine.ExportCsv(path, sep, _decimalSign);
            });
            Status.Text = $"{text} · saved as {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void SetBusy(bool busy, string? text)
    {
        _busy = busy;
        RunButton.IsEnabled = !busy;
        ExportButton.IsEnabled = KeepButton.IsEnabled = !busy && _engine.Result is { Columns.Count: > 0 };
        if (text != null)
        {
            Status.Foreground = Brushes.Black;
            Status.Text = text;
        }
    }

    private void ShowError(string message)
    {
        Status.Foreground = new SolidColorBrush(Color.FromRgb(0xA3, 0x1F, 0x1F));
        Status.Text = message.ReplaceLineEndings(" ");
    }
}
