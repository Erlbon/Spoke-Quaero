using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Roda.Common;

namespace Quaero;

/// <summary>3372A: the last runs, newest first; a double-click or Use puts the SQL back in the box.</summary>
public sealed class HistoryWindow : Window
{
    public string? Chosen { get; private set; }

    public HistoryWindow(Window owner, IReadOnlyList<HistoryEntry> entries, Action clear)
    {
        Title = "History";
        Owner = owner;
        Resources = owner.Resources;
        Width = 900;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(StyleProperty, "RodaWindow");
        SetResourceReference(BackgroundProperty, "SettingsWindowBackground");
        SetResourceReference(ForegroundProperty, "RodaBarText");
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;

        var list = new ListView { Margin = new Thickness(8, 8, 8, 4) };
        list.SetResourceReference(BackgroundProperty, "SettingsContentBackground");
        list.SetResourceReference(BorderBrushProperty, "PaneLine");
        var grid = new GridView();
        grid.Columns.Add(new GridViewColumn { Header = "When", Width = 130, DisplayMemberBinding = new System.Windows.Data.Binding("When") });
        grid.Columns.Add(new GridViewColumn { Header = "On", Width = 130, DisplayMemberBinding = new System.Windows.Data.Binding("On") });
        grid.Columns.Add(new GridViewColumn { Header = "Result", Width = 170, DisplayMemberBinding = new System.Windows.Data.Binding("Result") });
        grid.Columns.Add(new GridViewColumn { Header = "SQL", Width = 420, DisplayMemberBinding = new System.Windows.Data.Binding("FirstLine") });
        list.View = grid;
        list.ItemsSource = entries.Select(e => new Row(e)).ToList();
        // the Result column is narrow: hovering a row shows a long error whole
        var rowStyle = new Style(typeof(ListViewItem), (Style)FindResource(typeof(ListViewItem)));
        rowStyle.Setters.Add(new Setter(ToolTipProperty, new System.Windows.Data.Binding("Result")));
        list.ItemContainerStyle = rowStyle;

        var use = new Button { Content = "Use", IsDefault = true, Padding = new Thickness(14, 2, 14, 2) };
        var clearButton = new Button { Content = "Clear history", Padding = new Thickness(14, 2, 14, 2) };
        var close = new Button { Content = "Close", IsCancel = true, Padding = new Thickness(14, 2, 14, 2), Margin = new Thickness(0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 8), Children = { use, clearButton, close } };

        void Choose()
        {
            if (list.SelectedItem is not Row row) return;
            Chosen = row.Entry.Sql;
            DialogResult = true;
        }
        use.Click += (_, _) => Choose();
        list.MouseDoubleClick += (_, _) => Choose();
        clearButton.Click += (_, _) =>
        {
            if (RodaQuestion.Ask(this, "Clear the whole history? The saved SQL of every run is deleted from this PC, and you cannot get it back. Open tabs and .sql files stay.", "Quaero", "Clear the history", sign: RodaQuestion.Warning) != true) return;
            clear();
            list.ItemsSource = null;
        };

        var panel = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(list);
        Content = panel;
    }

    private sealed class Row
    {
        public Row(HistoryEntry entry) => Entry = entry;

        public HistoryEntry Entry { get; }

        public string When => Entry.Time.ToString("yyyy-MM-dd HH:mm");

        public string On => RodaLanguage.Text(Entry.Target);

        public string Result => Entry.Error != null ? RodaLanguage.Text("failed: " + Entry.Error).ReplaceLineEndings(" ")
            : RodaLanguage.Text(Entry.Rows == null ? $"done · {Entry.Seconds:0.0} s" : $"{Entry.Rows:N0} rows · {Entry.Seconds:0.0} s");

        public string FirstLine => Entry.Sql.Trim().ReplaceLineEndings(" ");
    }
}
