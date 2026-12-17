using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Quaero.Tests;

public sealed class WorkStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quaero-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void TabsComeBackAsTheyWereLeftIncludingUnsavedChangesToAFile()
    {
        var store = new WorkStore(Path.Combine(_dir, "new folder"));
        store.SaveTabs(new[]
        {
            new TabState("Query 1", null, "select 1", "Files and kept results", false),
            new TabState("sales.sql", "C:/x/sales.sql", "select 2 -- edited", "Warehouse", true),
        }, 1);

        var (tabs, selected) = new WorkStore(Path.Combine(_dir, "new folder")).LoadTabs();

        Assert.Equal(1, selected);
        Assert.Equal(new[] { "select 1", "select 2 -- edited" }, tabs.Select(t => t.Sql));
        Assert.True(tabs[1].Dirty);
        Assert.Equal("C:/x/sales.sql", tabs[1].File);
    }

    [Fact]
    public void HistoryIsNewestFirstKeepsOnlyTheLast500AndCanBeCleared()
    {
        var store = new WorkStore(_dir);
        for (var i = 0; i < WorkStore.HistoryLimit + 5; i++)
            store.AddHistory(new HistoryEntry(new DateTime(2026, 12, 17).AddMinutes(i), "Files", $"select {i}", i, 0.1, null));

        var history = store.LoadHistory();

        Assert.Equal(WorkStore.HistoryLimit, history.Count);
        Assert.Equal($"select {WorkStore.HistoryLimit + 4}", history[0].Sql);
        Assert.Equal("select 5", history[^1].Sql);
        store.ClearHistory();
        Assert.Empty(store.LoadHistory());
    }

    [Fact]
    public void ADamagedFileIsTreatedAsEmptyNotAsACrash()
    {
        File.WriteAllText(Path.Combine(_dir, "tabs.json"), "{ not json");
        File.WriteAllText(Path.Combine(_dir, "history.json"), "[");
        var store = new WorkStore(_dir);

        Assert.Empty(store.LoadTabs().Tabs);
        Assert.Empty(store.LoadHistory());
    }
}
