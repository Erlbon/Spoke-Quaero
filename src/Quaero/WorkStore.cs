using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Roda.Common;

namespace Quaero;

/// <summary>A tab as it is kept between runs (3370B). A tab on a .sql file keeps the file's path and, when changed, the unsaved text.</summary>
public sealed record TabState(string Title, string? File, string Sql, string Target, bool Dirty);

/// <summary>One run in the history (3372A): when, where, what, and how it ended.</summary>
public sealed record HistoryEntry(DateTime Time, string Target, string Sql, long? Rows, double Seconds, string? Error);

/// <summary>
/// 3370B and 3372A: the tabs and the run history, two small files in Quaero's own folder, on this PC only.
/// The history holds the SQL as written, so it is never sent anywhere; Clear empties it.
/// </summary>
public sealed class WorkStore
{
    public const int HistoryLimit = 500;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string _folder;

    public WorkStore(string folder) => _folder = folder;

    // only when the program asks: a test that uses this class must not move the user's files
    public static string DefaultFolder => field ??=
        RodaSettings.ProgramFolder("Quaero", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Spoke-Quaero"));

    private string TabsFile => Path.Combine(_folder, "tabs.json");

    private string HistoryFile => Path.Combine(_folder, "history.json");

    public (List<TabState> Tabs, int Selected) LoadTabs()
    {
        var saved = Read<SavedTabs>(TabsFile);
        return saved == null ? (new List<TabState>(), 0) : (saved.Tabs, saved.Selected);
    }

    public void SaveTabs(IEnumerable<TabState> tabs, int selected) => Write(TabsFile, new SavedTabs(tabs.ToList(), selected));

    /// <summary>Newest first.</summary>
    public List<HistoryEntry> LoadHistory() => Read<List<HistoryEntry>>(HistoryFile) ?? new();

    public void AddHistory(HistoryEntry entry)
    {
        var history = LoadHistory();
        history.Insert(0, entry);
        Write(HistoryFile, history.Take(HistoryLimit).ToList());
    }

    public void ClearHistory() => Write(HistoryFile, new List<HistoryEntry>());

    private sealed record SavedTabs(List<TabState> Tabs, int Selected);

    // a file that cannot be read (damaged, or written by hand) is treated as empty: it holds only conveniences
    private static T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    }
}
