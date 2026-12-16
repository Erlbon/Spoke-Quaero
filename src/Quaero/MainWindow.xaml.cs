using System;
using System.IO;
using System.Linq;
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

    private readonly QueryEngine _engine = new();
    private bool _busy;
    private char _decimalSign = '.';

    public MainWindow(string[] files)
    {
        InitializeComponent();
        SeparatorBox.ItemsSource = Separators.Select(s => s.Label).ToList();
        SeparatorBox.SelectedIndex = 0;
        Closed += (_, _) => _engine.Dispose();
        Loaded += (_, _) => OpenFiles(files);
    }

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "CSV files (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|All files (*.*)|*.*",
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
                var source = _engine.Open(file);
                first ??= source;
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
        SetBusy(true, "Running...");
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        try
        {
            var result = await Task.Run(() => _engine.Run(sql));
            ShowResult(result);
            var sep = _engine.SeparatorFor(sql);
            var index = Array.FindIndex(Separators, s => s.Char == sep);
            SeparatorBox.SelectedIndex = index >= 0 ? index : 0;
            _decimalSign = _engine.DecimalSignFor(sql);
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

    private void ShowResult(QueryResult result)
    {
        for (var i = 0; i < result.Columns.Count; i++)
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = result.Columns[i].Replace("_", "__"),
                Binding = new Binding($"[{i}]"),
            });
        Grid.ItemsSource = new RowPages(result.RowCount, _engine.GetRows);
        ExportButton.IsEnabled = result.Columns.Count > 0;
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
        ExportButton.IsEnabled = !busy && _engine.Result is { Columns.Count: > 0 };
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
