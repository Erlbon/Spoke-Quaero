using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.CodeCompletion;
using Microsoft.Win32;
using Roda.Common;

namespace Quaero;

public partial class MainWindow : Window
{
    public static readonly RoutedCommand RunCommand = new();
    public static readonly RoutedCommand NewTabCommand = new();
    public static readonly RoutedCommand CloseTabCommand = new();

    private static readonly (char Char, string Label)[] Separators =
        { (';', "; semicolon"), (',', ", comma"), ('\t', "Tab"), ('|', "| bar") };

    private static readonly string LoadingMarker = RodaLanguage.Text("Loading...");
    private const string FilesTarget = "Files and kept results";

    /// <summary>A table or view in a tree: of a server, or (Server null) an opened file, sheet or kept result.</summary>
    private sealed record TableNode(string Name, ServerConnection? Server);

    private sealed record ColumnNode(string Name);

    /// <summary>3370B: a query tab. The SQL and the target are the tab's; its result is kept by the engine under the tab's Id.</summary>
    private sealed class QueryTab : INotifyPropertyChanged
    {
        private string _title;
        private string _sql;

        public QueryTab(int id, string title, string sql, string target, string? file = null)
        {
            Id = id;
            _title = title;
            _sql = sql;
            Target = target;
            File = file;
            SavedText = sql;
        }

        public int Id { get; }

        public string? File { get; set; }

        public string Target { get; set; }

        /// <summary>What the file holds as far as this tab knows; a tab on a file is changed when its SQL differs.</summary>
        public string SavedText { get; set; }

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                Changed();
            }
        }

        public string Sql
        {
            get => _sql;
            set
            {
                _sql = value;
                Changed();
            }
        }

        public bool Dirty => File != null && Sql != SavedText;

        public string Display => (Dirty ? "● " : "") + Title;

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Display)));

        // what screen readers and UI automation read as the tab's name
        public override string ToString() => Display;
    }

    private readonly QueryEngine _engine = new();
    private readonly ConnectionStore _store = new(ConnectionStore.DefaultPath);
    private readonly WorkStore _work = new(WorkStore.DefaultFolder);
    private readonly ObservableCollection<QueryTab> _tabs = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch _activity = new();
    private List<ServerConnection> _servers = new();
    private CancellationTokenSource? _cancel;
    private string _activityText = "";
    private bool _busy;
    private int _workingCount;
    private bool _barOwnedByWorking;
    private bool _switching;
    private int _nextTab;
    private char _decimalSign = '.';
    private CompletionWindow? _completion;
    private readonly Dictionary<string, IReadOnlyList<(string Name, string Type)>> _fileColumns = new();

    public MainWindow(string[] files)
    {
        InitializeComponent();
        SqlBox.SyntaxHighlighting = SqlWords.Highlighting(Roda.Common.RodaSettings.IsDark);
        _ = new BracketHighlighter(SqlBox);
        SqlBox.TextArea.TextEntered += OnSqlTextEntered;
        SeparatorBox.ItemsSource = Separators.Select(s => s.Label).ToList();
        SeparatorBox.SelectedIndex = 0;
        AiFormatBox.ItemsSource = new[] { "CSV", "Parquet" };
        AiFormatBox.SelectedIndex = 0;
        _tick.Tick += (_, _) => ShowActivity();
        TabStrip.ItemsSource = _tabs;
        ReloadServers();
        RestoreTabs();
        Closing += (_, _) => RememberTabs();
        Closed += (_, _) => _engine.Dispose();
        Loaded += (_, _) => _ = OpenFiles(files);
    }

    private QueryTab? Current => TabStrip.SelectedItem as QueryTab;

    // ---- tabs (3370B) ----

    private QueryTab NewTab(string sql = "", string? file = null, string? title = null)
    {
        var tab = new QueryTab(_nextTab++, title ?? RodaLanguage.Text($"Query {_nextTab}"), sql, TargetBox.SelectedItem as string ?? FilesTarget, file);
        _tabs.Add(tab);
        TabStrip.SelectedItem = tab;
        return tab;
    }

    private void RestoreTabs()
    {
        var (saved, selected) = _work.LoadTabs();
        foreach (var state in saved)
        {
            var file = state.File != null && File.Exists(state.File) ? state.File : null;
            var tab = new QueryTab(_nextTab++, state.Title, state.Sql, state.Target, file);
            if (file != null)
            {
                try
                {
                    // a file's text is read afresh, unless the tab held changes that were never saved
                    var text = File.ReadAllText(file);
                    tab.SavedText = text;
                    if (!state.Dirty) tab.Sql = text;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // a locked file must not stop Quaero from starting: the tab keeps the SQL saved with it
                }
            }
            _tabs.Add(tab);
        }
        if (_tabs.Count == 0) NewTab();
        else TabStrip.SelectedIndex = Math.Clamp(selected, 0, _tabs.Count - 1);
    }

    private void RememberTabs()
    {
        try
        {
            _work.SaveTabs(_tabs.Select(t => new TabState(t.Title, t.File, t.Sql, t.Target, t.Dirty)), TabStrip.SelectedIndex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the tabs are a convenience: not being able to keep them must not stop Quaero from closing
        }
    }

    private void OnTabSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_switching || Current is not { } tab) return;
        _switching = true;
        SqlBox.Text = tab.Sql;
        TargetBox.SelectedItem = TargetBox.Items.Contains(tab.Target) ? tab.Target : FilesTarget;
        _engine.Slot = tab.Id;
        if (_engine.Result is { } result) ShowResult(result);
        else ClearResult();
        _switching = false;
    }

    private void OnSqlChanged(object? sender, EventArgs e)
    {
        if (_switching || Current is not { } tab) return;
        tab.Sql = SqlBox.Text;
    }

    // ---- completion (3371B): after a few letters, or Ctrl+Space ----

    private void OnSqlTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (_completion == null && e.Text.Length == 1 && (char.IsLetterOrDigit(e.Text[0]) || e.Text[0] == '_')) ShowCompletion(3);
    }

    private void OnSqlKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        ShowCompletion(0);
    }

    private void ShowCompletion(int minPrefix)
    {
        var area = SqlBox.TextArea;
        var start = SqlWords.WordStart(SqlBox.Text, area.Caret.Offset);
        var prefix = SqlBox.Text[start..area.Caret.Offset];
        if (prefix.Length < minPrefix) return;
        var offers = SqlWords.Offers(prefix, KnownNames());
        if (offers.Count == 0) return;
        var window = new CompletionWindow(area) { StartOffset = start };
        foreach (var offer in offers) window.CompletionList.CompletionData.Add(offer);
        RodaLanguage.SetKeep(window, true);   // names and SQL words; an entry translates its own kind
        window.CompletionList.SelectItem(prefix);
        _completion = window;
        window.Closed += (_, _) => _completion = null;
        window.Show();
    }

    /// <summary>
    /// What Quaero already knows by name, without asking a server: the opened files, sheets and kept results with their
    /// columns, and the server tables and columns already opened in the tree.
    /// </summary>
    private IEnumerable<SqlCompletion> KnownNames()
    {
        foreach (var name in _engine.Sources.Select(s => s.Name).Concat(_engine.KeptTables))
            yield return new SqlCompletion(name, "table");
        foreach (var (table, columns) in _fileColumns)
            foreach (var column in columns)
                yield return new SqlCompletion(column.Name, $"column of {table}", AsName(column.Name));
        foreach (var server in ServerTree.Items.OfType<TreeViewItem>().Where(n => n.Tag is ServerConnection))
            foreach (var node in server.Items.OfType<TreeViewItem>().Where(n => n.Tag is TableNode))
            {
                var table = (TableNode)node.Tag;
                yield return new SqlCompletion(table.Name, $"table on {table.Server?.Name}");
                foreach (var column in node.Items.OfType<TreeViewItem>().Where(n => n.Tag is ColumnNode))
                    yield return new SqlCompletion(((ColumnNode)column.Tag).Name, $"column of {table.Name}", AsName(((ColumnNode)column.Tag).Name));
            }
    }

    private void CacheColumns()
    {
        foreach (var name in _engine.Sources.Select(s => s.Name).Concat(_engine.KeptTables))
            if (!_fileColumns.ContainsKey(name)) _fileColumns[name] = _engine.ColumnsOf(name);
    }

    private void OnTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_switching || Current is not { } tab || TargetBox.SelectedItem is not string target) return;
        tab.Target = target;
    }

    private void OnNewTab(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_busy) NewTab();
    }

    private void OnCloseTab(object sender, RoutedEventArgs e)
    {
        if (!_busy && ((FrameworkElement)sender).Tag is QueryTab tab) CloseTab(tab);
    }

    private void OnCloseCurrentTab(object sender, ExecutedRoutedEventArgs e)
    {
        if (!_busy && Current is { } tab) CloseTab(tab);
    }

    private void CloseTab(QueryTab tab)
    {
        var neverSaved = tab.File == null && !string.IsNullOrWhiteSpace(tab.Sql);
        if (tab.Dirty || neverSaved)
        {
            var question = neverSaved ? $"Save the SQL of {tab.Title}? It is not in a file yet." : $"Save the changes to {tab.Title}?";
            var save = RodaQuestion.Ask(this, question, "Quaero", "Save", "Do not save");
            if (save == null || (save == true && !SaveTab(tab))) return;
        }
        var index = _tabs.IndexOf(tab);
        var wasCurrent = tab == Current;
        _tabs.Remove(tab);
        _engine.DropResult(tab.Id);
        if (_tabs.Count == 0) NewTab();
        else if (wasCurrent) TabStrip.SelectedIndex = Math.Min(index, _tabs.Count - 1);
    }

    private void OnSaveSql(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is { } tab) SaveTab(tab);
    }

    /// <summary>Writes the tab's SQL to its file, asking for one the first time. False when the user cancelled or it could not be written.</summary>
    private bool SaveTab(QueryTab tab)
    {
        var path = tab.File;
        if (path == null)
        {
            var dialog = new SaveFileDialog { Filter = RodaLanguage.Text("SQL file (*.sql)") + "|*.sql", FileName = tab.Title + ".sql", DefaultExt = ".sql" };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }
        try
        {
            File.WriteAllText(path, tab.Sql, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"{Path.GetFileName(path)} could not be saved: {ex.Message}");
            return false;
        }
        tab.File = path;
        tab.Title = Path.GetFileName(path);
        tab.SavedText = tab.Sql;
        tab.Changed();
        return true;
    }

    private void OpenSqlFile(string path)
    {
        path = Path.GetFullPath(path);
        var open = _tabs.FirstOrDefault(t => string.Equals(t.File, path, StringComparison.OrdinalIgnoreCase));
        if (open != null)
        {
            TabStrip.SelectedItem = open;
            return;
        }
        var text = File.ReadAllText(path);
        // an empty scratch tab is used up rather than left beside the file
        if (Current is { File: null } scratch && string.IsNullOrWhiteSpace(scratch.Sql))
        {
            scratch.File = path;
            scratch.Title = Path.GetFileName(path);
            scratch.Sql = scratch.SavedText = text;
            _switching = true;
            SqlBox.Text = text;
            _switching = false;
            return;
        }
        NewTab(text, path, Path.GetFileName(path));
    }

    // ---- opening files ----

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = RodaLanguage.Text("CSV, Excel and SQL files (*.csv;*.tsv;*.txt;*.xlsx;*.xlsm;*.sql)") + "|*.csv;*.tsv;*.txt;*.xlsx;*.xlsm;*.sql|" + RodaLanguage.Text("All files (*.*)") + "|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true) _ = OpenFiles(dialog.FileNames);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _ = OpenFiles(files);
    }

    /// <summary>Opens the files; with an empty SQL box the first data file is shown at once, so a file opens to its rows.</summary>
    private async Task OpenFiles(string[] files)
    {
        if (_busy || files.Length == 0) return;
        CsvSource? first = null;
        SetBusy(true);
        try
        {
            foreach (var file in files)
            {
                try
                {
                    if (file.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)) OpenSqlFile(file);
                    else
                    {
                        var opened = await Working($"Opening {Path.GetFileName(file)}...", () => _engine.OpenFile(file));
                        first ??= opened[0];
                    }
                }
                catch (Exception ex)
                {
                    ShowError($"{Path.GetFileName(file)} could not be opened: {ex.Message}");
                    return;
                }
            }
            // the columns are read once here, for the completion list
            await Working("Reading the columns...", () =>
            {
                CacheColumns();
                return 0;
            });
        }
        finally
        {
            SetBusy(false);
            RefreshSources();
        }
        if (first != null && string.IsNullOrWhiteSpace(SqlBox.Text))
        {
            SqlBox.Text = $"select * from {first.Name}";
            _ = RunAsync();
        }
    }

    private void RefreshSources()
    {
        SourceTree.Items.Clear();
        foreach (var source in _engine.Sources)
            SourceTree.Items.Add(new TreeViewItem { Header = source.Name, ToolTip = source.Path, Tag = new TableNode(source.Name, null), Items = { LoadingMarker } });
    }

    // ---- running ----

    private void OnRun(object sender, ExecutedRoutedEventArgs e) => _ = RunAsync();

    private async Task RunAsync()
    {
        var sql = SqlBox.SelectedText.Length > 0 ? SqlBox.SelectedText : SqlBox.Text;
        if (_busy || string.IsNullOrWhiteSpace(sql)) return;
        var server = TargetBox.SelectedIndex > 0 ? _servers[TargetBox.SelectedIndex - 1] : null;
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        SetBusy(true);
        StartActivity("Running...");
        CancelButton.Visibility = Visibility.Visible;
        ClearResult();
        try
        {
            QueryResult result;
            if (server == null)
            {
                result = await Task.Run(() => _engine.Run(sql, cancel.Token));
            }
            else
            {
                var password = _store.Password(server.Name);
                result = await Task.Run(() => _engine.RunServer(server, password, sql, cancel.Token, rows =>
                    Dispatcher.BeginInvoke(() => _activityText = $"Fetching from {server.Name}: {rows:N0} rows")));
            }
            StopActivity();
            ShowResult(result);
            Remember(new HistoryEntry(DateTime.Now, server?.Name ?? FilesTarget, sql, result.Columns.Count == 0 ? null : result.RowCount, result.Elapsed.TotalSeconds, null));
            var sep = _engine.SeparatorFor(sql);
            var index = Array.FindIndex(Separators, s => s.Char == sep);
            SeparatorBox.SelectedIndex = index >= 0 ? index : 0;
            _decimalSign = _engine.DecimalSignFor(sql);
        }
        catch (Exception ex)
        {
            StopActivity();
            if (cancel.IsCancellationRequested) ShowError("Cancelled.");
            else
            {
                ShowError(ex.Message);
                Remember(new HistoryEntry(DateTime.Now, server?.Name ?? FilesTarget, sql, null, _activity.Elapsed.TotalSeconds, ex.Message));
            }
        }
        finally
        {
            StopActivity();
            CancelButton.Visibility = Visibility.Collapsed;
            _cancel = null;
            SetBusy(false);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void Remember(HistoryEntry entry)
    {
        try
        {
            _work.AddHistory(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the history is a convenience: not being able to write it must not turn a good query into an error
        }
    }

    private void OnHistory(object sender, RoutedEventArgs e)
    {
        var window = new HistoryWindow(this, _work.LoadHistory(), _work.ClearHistory);
        if (window.ShowDialog() == true && window.Chosen != null) SqlBox.Text = window.Chosen;
    }

    // ---- progress (3375A: every longer process shows a moving bar and its elapsed time) ----

    private void StartActivity(string text)
    {
        _barOwnedByWorking = false;
        _activityText = text;
        _activity.Restart();
        ActivityBar.Visibility = Visibility.Visible;
        Status.SetResourceReference(ForegroundProperty, "RodaBarText");
        ShowActivity();
        _tick.Start();
    }

    private void ShowActivity() => Status.Text = RodaLanguage.Text($"{_activityText} · {Elapsed(_activity.Elapsed)}");

    private void StopActivity()
    {
        _tick.Stop();
        _activity.Stop();
        ActivityBar.Visibility = Visibility.Collapsed;
    }

    public static string Elapsed(TimeSpan time) =>
        time.TotalSeconds < 60 ? $"{time.TotalSeconds:0} s" : $"{(int)time.TotalMinutes}:{time.Seconds:00} min";

    /// <summary>
    /// Runs the work off the window's thread under the progress bar; inside another running process it just runs. The bar is
    /// stopped when the last such read ends, and not at all if a run has taken the bar over meanwhile (3733).
    /// </summary>
    private async Task<T> Working<T>(string text, Func<T> work)
    {
        if (_workingCount++ == 0 && !_tick.IsEnabled)
        {
            StartActivity(text);
            _barOwnedByWorking = true;
        }
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            if (--_workingCount == 0 && _barOwnedByWorking)
            {
                StopActivity();
                Status.Text = "";
            }
        }
    }

    // ---- servers and the trees (3373A) ----

    private void ReloadServers()
    {
        _servers = _store.Load();
        if (_store.TakeNotice() is { } notice) RodaQuestion.Tell(this, notice, "Quaero", RodaQuestion.Warning);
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
                var sure = RodaQuestion.Ask(this, $"Remove the connection {server.Name} and its saved password from this PC? You cannot get them back. The database does not change.", "Quaero", "Remove", sign: RodaQuestion.Warning);
                if (sure != true) return;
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
            var kept = new TreeViewItem { Header = RodaLanguage.Text("Kept results"), IsExpanded = true };
            foreach (var name in _engine.KeptTables)
                kept.Items.Add(new TreeViewItem { Header = name, Tag = new TableNode(name, null), Items = { LoadingMarker } });
            ServerTree.Items.Add(kept);
        }
    }

    private void OnNewConnection(object sender, RoutedEventArgs e) => EditConnection(null);

    private void EditConnection(ServerConnection? existing)
    {
        var dialog = new ConnectionDialog(existing, existing == null ? null : _store.Password(existing.Name),
            existing == null ? _store.Load().Select(c => c.Name).ToList() : Array.Empty<string>()) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Connection == null) return;
        try
        {
            _store.Save(dialog.Connection, dialog.Password, isNew: existing == null);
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
        if (e.OriginalSource is not TreeViewItem node || node.Items.Count != 1 || node.Items[0] as string != LoadingMarker) return;
        try
        {
            switch (node.Tag)
            {
                case ServerConnection server:
                    var password = _store.Password(server.Name);
                    var tables = await Working($"Reading the tables of {server.Name}...", () =>
                    {
                        using var connection = server.Open(password);
                        return ServerConnection.Tables(connection);
                    });
                    node.Items.Clear();
                    foreach (var table in tables)
                        node.Items.Add(new TreeViewItem { Header = table, Tag = new TableNode(table, server), Items = { LoadingMarker } });
                    break;
                case TableNode { Server: { } owner } table:
                    var secret = _store.Password(owner.Name);
                    var columns = await Working($"Reading the columns of {table.Name}...", () =>
                    {
                        using var connection = owner.Open(secret);
                        return ServerConnection.Columns(connection, table.Name);
                    });
                    ShowColumns(node, columns);
                    break;
                case TableNode table:
                    // the engine's one connection is in use while a query or an open runs: the node waits and is tried again
                    if (_busy)
                    {
                        node.IsExpanded = false;
                        break;
                    }
                    ShowColumns(node, _engine.ColumnsOf(table.Name));
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowError($"{(node.Header as string)}: {ex.Message}");
            node.IsExpanded = false;
        }
    }

    private static void ShowColumns(TreeViewItem node, IReadOnlyList<(string Name, string Type)> columns)
    {
        node.Items.Clear();
        foreach (var (name, type) in columns)
            node.Items.Add(new TreeViewItem { Header = $"{name}   {type}", Tag = new ColumnNode(name) });
    }

    private static string AsName(string column) => Regex.IsMatch(column, @"^[A-Za-z_][A-Za-z0-9_]*$") ? column : ServerConnection.QuoteName(null, column);

    private void OnTreeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (((TreeView)sender).SelectedItem is not TreeViewItem node) return;
        switch (node.Tag)
        {
            case ServerConnection server:
                TargetBox.SelectedItem = server.Name;
                break;
            case TableNode table:
                TargetBox.SelectedItem = table.Server?.Name ?? FilesTarget;
                SqlBox.SelectedText = table.Server == null ? table.Name : string.Join(".", table.Name.Split('.', 2).Select(part => ServerConnection.QuoteName(table.Server, part)));
                break;
            case ColumnNode column:
                var owner = (node.Parent as TreeViewItem)?.Tag is TableNode { Server: { } columnServer } ? columnServer : null;
                SqlBox.SelectedText = ServerConnection.QuoteName(owner, column.Name);
                break;
        }
        e.Handled = true;
    }

    private void OnKeep(object sender, RoutedEventArgs e)
    {
        var name = AskName("result");
        if (name == null) return;
        _engine.KeepResult(name);
        CacheColumns();
        ReloadServers();
    }

    private string? AskName(string suggestion)
    {
        var box = new TextBox { Text = suggestion, Margin = new Thickness(0, 0, 0, 10) };
        var ok = new Button { Content = "Keep", IsDefault = true, Padding = new Thickness(14, 2, 14, 2) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { ok, cancel } };
        var window = new Window
        {
            Resources = Resources, Style = (Style)FindResource("RodaWindow"), Title = "Keep as table", Width = 300, SizeToContent = SizeToContent.Height, Owner = this, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground,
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

    // ---- the result ----

    private void ClearResult()
    {
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        AiButton.IsEnabled = ExportButton.IsEnabled = KeepButton.IsEnabled = false;
        if (!_busy) Status.Text = "";
    }

    private void ShowResult(QueryResult result)
    {
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        for (var i = 0; i < result.Columns.Count; i++)
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = result.Columns[i].Replace("_", "__"),
                Binding = new Binding($"[{i}]"),
            });
        Grid.ItemsSource = new RowPages(result.RowCount, _engine.GetRows);
        AiButton.IsEnabled = ExportButton.IsEnabled = KeepButton.IsEnabled = result.Columns.Count > 0;
        Status.SetResourceReference(ForegroundProperty, "RodaBarText");
        Status.Text = RodaLanguage.Text(result.Columns.Count == 0
            ? $"Done · {result.Elapsed.TotalSeconds:0.00} s"
            : $"{result.RowCount:N0} {(result.RowCount == 1 ? "row" : "rows")} · {result.Elapsed.TotalSeconds:0.00} s");
    }

    /// <summary>3374A: a click on a header sorts the whole result by that column (a second click flips it); the engine does the sorting.</summary>
    private void OnGridSorting(object? sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (_busy) return;
        var index = Grid.Columns.IndexOf(e.Column);
        var descending = e.Column.SortDirection == System.ComponentModel.ListSortDirection.Ascending;
        _ = SortAsync(index, descending);
    }

    private async Task SortAsync(int index, bool descending)
    {
        var column = Grid.Columns[index];
        var name = _engine.Result!.Columns[index];
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        SetBusy(true);
        StartActivity($"Sorting by {name}...");
        CancelButton.Visibility = Visibility.Visible;
        try
        {
            await Task.Run(() => _engine.SortResult(index, descending, cancel.Token));
            StopActivity();
            var result = _engine.Result!;
            Grid.ItemsSource = new RowPages(result.RowCount, _engine.GetRows);
            foreach (var other in Grid.Columns) other.SortDirection = null;
            column.SortDirection = descending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
            Status.SetResourceReference(ForegroundProperty, "RodaBarText");
            Status.Text = RodaLanguage.Text($"{result.RowCount:N0} {(result.RowCount == 1 ? "row" : "rows")} · sorted by {name} {(descending ? "descending" : "ascending")} in {Elapsed(_activity.Elapsed)}");
        }
        catch (Exception ex)
        {
            StopActivity();
            ShowError(cancel.IsCancellationRequested ? "Cancelled." : ex.Message);
        }
        finally
        {
            StopActivity();
            CancelButton.Visibility = Visibility.Collapsed;
            _cancel = null;
            SetBusy(false);
        }
    }

    private async void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = RodaLanguage.Text("CSV file (*.csv)") + "|*.csv|" + RodaLanguage.Text("Excel workbook (*.xlsx)") + "|*.xlsx",
            FileName = "result",
        };
        if (dialog.ShowDialog(this) != true) return;
        var path = dialog.FileName;
        var sep = Separators[Math.Max(0, SeparatorBox.SelectedIndex)].Char;
        var xlsx = path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);
        var text = Status.Text;
        SetBusy(true);
        StartActivity("Exporting...");
        try
        {
            await Task.Run(() =>
            {
                if (xlsx) _engine.ExportXlsx(path);
                else _engine.ExportCsv(path, sep, _decimalSign);
            });
            StopActivity();
            Status.Text = RodaLanguage.Text($"{text} · saved as {Path.GetFileName(path)} in {Elapsed(_activity.Elapsed)}");
        }
        catch (Exception ex)
        {
            StopActivity();
            ShowError(ex.Message);
        }
        finally
        {
            StopActivity();
            SetBusy(false);
        }
    }

    // 3684B: the whole result as a file in a folder the user picks (CSV with a comma and a decimal point, or Parquet), its path on the clipboard
    private async void OnSaveForAi(object sender, RoutedEventArgs e)
    {
        var folder = new OpenFolderDialog { Title = RodaLanguage.Text("Choose the folder for the file") };
        if (folder.ShowDialog(this) != true) return;
        var parquet = AiFormatBox.SelectedIndex == 1;
        var path = Path.Combine(folder.FolderName, $"quaero-result-{DateTime.Now:yyyyMMdd-HHmmss}{(parquet ? ".parquet" : ".csv")}");
        var text = Status.Text;
        SetBusy(true);
        StartActivity("Saving...");
        try
        {
            await Task.Run(() =>
            {
                if (parquet) _engine.ExportParquet(path);
                else _engine.ExportCsv(path, ',', '.');
            });
            StopActivity();
            Clipboard.SetText(path);
            Status.Text = RodaLanguage.Text($"{text} · saved as {path}, the path is on the clipboard");
        }
        catch (Exception ex)
        {
            StopActivity();
            ShowError(ex.Message);
        }
        finally
        {
            StopActivity();
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RunButton.IsEnabled = !busy;
        TabStrip.IsEnabled = !busy;
        AiButton.IsEnabled = ExportButton.IsEnabled = KeepButton.IsEnabled = !busy && _engine.Result is { Columns.Count: > 0 };
    }

    private void ShowError(string message)
    {
        Status.SetResourceReference(ForegroundProperty, "RodaBarBatteryLow");
        Status.Text = RodaLanguage.Text(message).ReplaceLineEndings(" ");
    }
}
