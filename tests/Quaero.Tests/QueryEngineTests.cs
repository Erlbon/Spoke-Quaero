using System;
using System.Data;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Threading;
using ClosedXML.Excel;
using Xunit;

namespace Quaero.Tests;

public sealed class QueryEngineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quaero-tests-").FullName;
    private readonly QueryEngine _engine = new();

    public void Dispose()
    {
        _engine.Dispose();
        Directory.Delete(_dir, true);
    }

    private string WriteCsv(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void OpenedCsvIsQueriedByItsShortNameAndLeftUnchanged()
    {
        var text = "region;amount\nØst;1204\nVest;300\nØst;880\n";
        var path = WriteCsv("sales 2026.csv", text);

        var source = _engine.Open(path);
        var result = _engine.Run("select region, sum(amount) as total from sales_2026 group by region order by region;");

        Assert.Equal("sales_2026", source.Name);
        Assert.Equal(';', source.Separator);
        Assert.Equal(new[] { "region", "total" }, result.Columns);
        Assert.Equal(2, result.RowCount);
        var rows = _engine.GetRows(0, 10);
        Assert.Equal("Vest", rows[0][0]);
        Assert.Equal("2084", rows[1][1]!.ToString());
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public void EachTabKeepsItsOwnResultUntilItIsDropped()
    {
        _engine.Slot = 0;
        _engine.Run("select 1 as a");
        _engine.Slot = 1;
        _engine.Run("select 'x' as b union all select 'y'");

        Assert.Equal(2, _engine.Result!.RowCount);
        _engine.Slot = 0;
        Assert.Equal(new[] { "a" }, _engine.Result!.Columns);
        Assert.Equal(1, Convert.ToInt32(_engine.GetRows(0, 5)[0][0]));

        _engine.DropResult(0);
        Assert.Null(_engine.Result);
        _engine.Slot = 1;
        Assert.Equal(2, _engine.GetRows(0, 5).Length);
    }

    [Fact]
    public void ALongQueryOnTheFilesCanBeCancelledAndKeepsNoResult()
    {
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(500);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            _engine.Run("select count(*) from range(100000000000) a, range(1000) b", cancel.Token));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"stopped after {watch.Elapsed}");
        Assert.Null(_engine.Result);
        Assert.Equal(1, _engine.Run("select 1").RowCount);
    }

    [Fact]
    public void SortingReordersTheWholeResultForTheGridKeepAndExportAlike()
    {
        _engine.Open(WriteCsv("t.csv", "id,name\n1,bo\n2,\n3,al\n4,cy\n"));
        _engine.Run("select * from t order by id");

        _engine.SortResult(1, false, default, 0);
        Assert.Equal(new[] { "al", "bo", "cy", null }, _engine.GetRows(0, 10).Select(r => (string?)r[1]));

        _engine.SortResult(1, true, default, 0);
        Assert.Equal(new[] { "cy", "bo", "al", null }, _engine.GetRows(0, 10).Select(r => (string?)r[1]));

        var kept = _engine.KeepResult("sorted");
        _engine.ExportCsv(Path.Combine(_dir, "out.csv"), ',', '.');
        Assert.Equal(new[] { "id,name", "4,cy", "1,bo", "3,al", "2," }, File.ReadAllLines(Path.Combine(_dir, "out.csv")));
        Assert.Equal(4, _engine.Run($"select * from {kept}").RowCount);
        Assert.Contains("free memory", Assert.Throws<InvalidOperationException>(() => _engine.SortResult(0, false, default, long.MaxValue / 2)).Message);
    }

    [Fact]
    public void AFilesColumnsAreListedWithTheirTypes()
    {
        _engine.Open(WriteCsv("t.csv", "id,name\n1,Ann\n"));

        Assert.Equal(new[] { ("id", "BIGINT"), ("name", "VARCHAR") }, _engine.ColumnsOf("t"));
    }

    [Fact]
    public void ExcelsWindowsCodePageCsvOpensWithItsLetters()
    {
        var path = Path.Combine(_dir, "kunder.csv");
        File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes("navn;by\r\nÅse;Tromsø\r\n"));

        _engine.Open(path);
        _engine.Run("select * from kunder");

        Assert.Equal(new object?[] { "Åse", "Tromsø" }, _engine.GetRows(0, 1)[0]);
    }

    [Fact]
    public void ACsvWithMixedLineEndingsStillOpens()
    {
        _engine.Open(WriteCsv("mixed.csv", "a;b\n1;x\n2;y\r\n"));

        Assert.Equal(2, _engine.Run("select * from mixed").RowCount);
    }

    [Theory]
    [InlineData("sales 2026.v2", "sales_2026_v2")]
    [InlineData("2026-kunder", "_2026_kunder")]
    [InlineData("blåbær", "blåbær")]
    public void TableNameFromFileName(string stem, string expected) =>
        Assert.Equal(expected, QueryEngine.TableName(stem));

    [Fact]
    public void TwoFilesWithTheSameNameGetDifferentTables()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "b"));
        var a = _engine.Open(WriteCsv("data.csv", "x\n1\n"));
        var b = _engine.Open(WriteCsv(Path.Combine("b", "data.csv"), "x\n2\n"));
        var again = _engine.Open(Path.Combine(_dir, "data.csv"));

        Assert.Equal("data", a.Name);
        Assert.Equal("data_2", b.Name);
        Assert.Same(a, again);
        Assert.Equal(2, _engine.Sources.Count);
    }

    [Fact]
    public void PagesFollowTheQueryOrderAcrossPageBoundaries()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 1234).Select(i => i.ToString()));
        _engine.Open(WriteCsv("n.csv", "n\n" + lines + "\n"));

        var result = _engine.Run("select n from n order by n desc");
        var pages = new RowPages(result.RowCount, _engine.GetRows);

        Assert.Equal(1234, pages.Count);
        Assert.Equal(1234L, Convert.ToInt64(((object?[])pages[0]!)[0]));
        Assert.Equal(734L, Convert.ToInt64(((object?[])pages[500]!)[0]));
        Assert.Equal(1L, Convert.ToInt64(((object?[])pages[1233]!)[0]));
    }

    [Fact]
    public void ScrollingThroughAResultHoldsOnlyTheLastPages()
    {
        var fetched = 0;
        var pages = new RowPages(1_000_000, (offset, count) =>
        {
            fetched++;
            return Enumerable.Range(0, count).Select(i => new object?[] { offset + i }).ToArray();
        });

        for (var i = 0; i < 20_000; i++) Assert.Equal((long)i, ((object?[])pages[i]!)[0]);

        Assert.Equal(20_000 / RowPages.PageSize, fetched);
        Assert.Equal(RowPages.PagesHeld, pages.PagesInMemory);
    }

    [Fact]
    public void AStatementThatIsNotAQueryRunsAndGivesNoColumns()
    {
        _engine.Open(WriteCsv("t.csv", "a,b\n1,2\n3,4\n"));

        var made = _engine.Run("create view big as select * from t where a > 1");
        var read = _engine.Run("select b from big");

        Assert.Empty(made.Columns);
        Assert.Equal(1, read.RowCount);
    }

    [Fact]
    public void ABadQuerySaysWhyAndLeavesNoResult()
    {
        _engine.Open(WriteCsv("t.csv", "a\n1\n"));
        _engine.Run("select a from t");

        var ex = Assert.ThrowsAny<Exception>(() => _engine.Run("select nope from t"));

        Assert.Contains("nope", ex.Message);
        Assert.Null(_engine.Result);
    }

    [Fact]
    public void CsvExportUsesTheSourceSeparatorAndWritesEveryRow()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 3000).Select(i => $"{i};name {i}"));
        _engine.Open(WriteCsv("people.csv", "id;name\n" + lines + "\n"));
        const string sql = "select id, name from people where id > 1000";
        _engine.Run(sql);

        var sep = _engine.SeparatorFor(sql);
        var output = Path.Combine(_dir, "out.csv");
        _engine.ExportCsv(output, sep, _engine.DecimalSignFor(sql));

        var written = File.ReadAllLines(output);
        Assert.Equal(';', sep);
        Assert.Equal("id;name", written[0]);
        Assert.Equal(2001, written.Length);
        Assert.Equal("3000;name 3000", written[^1]);
    }

    [Fact]
    public void ParquetExportHoldsEveryRowOfTheResult()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 3000).Select(i => $"{i};name {i}"));
        _engine.Open(WriteCsv("people.csv", "id;name\n" + lines + "\n"));
        _engine.Run("select id, name from people where id > 1000 order by id desc");
        var output = Path.Combine(_dir, "out.parquet");

        _engine.ExportParquet(output);

        _engine.Run($"select count(*) as n, min(id) as low, max(id) as high from read_parquet('{output.Replace("'", "''")}')");
        var row = _engine.GetRows(0, 1)[0];
        Assert.Equal(new object?[] { 2000L, 1001L, 3000L }.Select(v => v?.ToString()), row.Select(v => v?.ToString()));
    }

    [Fact]
    public void ADecimalCommaIsReadAsANumberAndWrittenBackAsAComma()
    {
        var source = _engine.Open(WriteCsv("beløp.csv", "navn;beløp\nÅse;12,5\nBo;3,25\n"));
        const string sql = "select navn, beløp, beløp * 2 as dobbelt from beløp order by navn desc";
        _engine.Run(sql);
        var output = Path.Combine(_dir, "out.csv");

        _engine.ExportCsv(output, _engine.SeparatorFor(sql), _engine.DecimalSignFor(sql));
        var semicolons = File.ReadAllLines(output);
        _engine.ExportCsv(output, ',', _engine.DecimalSignFor(sql));
        var commas = File.ReadAllLines(output);

        Assert.Equal(',', source.DecimalSign);
        Assert.Equal("Åse;12,5;25,0", semicolons[1]);
        Assert.Equal("Åse,12.5,25.0", commas[1]);
    }

    [Theory]
    [InlineData(new[] { ';' }, ",", ';')]
    [InlineData(new[] { ';', ';' }, ",", ';')]
    [InlineData(new[] { ';', ',' }, ";", ';')]
    [InlineData(new char[0], ";", ';')]
    [InlineData(new char[0], ",", ',')]
    public void SeparatorAndDecimalSignRule(char[] used, string windows, char expected) =>
        Assert.Equal(expected, QueryEngine.SourcesElseWindows(used, windows, ','));

    [Fact]
    public void XlsxExportHasHeaderAndTypedValues()
    {
        _engine.Open(WriteCsv("t.csv", "name,amount,day\nÅse,12.5,2026-12-16\nBo,,2026-12-17\n"));
        _engine.Run("select *, cast(21 as hugeint) as big from t order by name desc");
        var output = Path.Combine(_dir, "out.xlsx");

        _engine.ExportXlsx(output);

        using var book = new XLWorkbook(output);
        var sheet = book.Worksheet(1);
        Assert.Equal("name", sheet.Cell(1, 1).GetText());
        Assert.Equal("Åse", sheet.Cell(2, 1).GetText());
        Assert.Equal(12.5, sheet.Cell(2, 2).GetDouble());
        Assert.Equal(new DateTime(2026, 12, 16), sheet.Cell(2, 3).GetDateTime());
        Assert.Equal(21, sheet.Cell(2, 4).GetDouble());
        Assert.True(sheet.Cell(3, 2).IsEmpty());
    }

    private static DbDataReader ServerRows(int count)
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(int));
        table.Columns.Add("name", typeof(string));
        table.Columns.Add("amount", typeof(decimal));
        table.Columns.Add("sent", typeof(DateTime));
        table.Columns.Add("raw", typeof(byte[]));
        for (var i = 1; i <= count; i++)
            table.Rows.Add(i, i % 2 == 0 ? null : $"name {i}", 12.5m * i, new DateTime(2026, 12, 17), new byte[] { 0xAB });
        return table.CreateDataReader();
    }

    [Fact]
    public void ServerRowsKeepTheirTypesAndJoinWithACsvAfterTheyAreKept()
    {
        _engine.Open(WriteCsv("names.csv", "id,city\n1,Oslo\n3,Bergen\n"));
        var result = _engine.Load(ServerRows(4), CancellationToken.None);

        Assert.Equal(new[] { "id", "name", "amount", "sent", "raw" }, result.Columns);
        var kept = _engine.KeepResult("orders from Sales");
        var joined = _engine.Run($"select n.city, o.amount from {kept} o join names n on n.id = o.id order by n.id");

        Assert.Equal("orders_from_Sales", kept);
        Assert.Equal(2, joined.RowCount);
        var rows = _engine.GetRows(0, 10);
        Assert.Equal("Oslo", rows[0][0]);
        Assert.Equal(37.5, rows[1][1]);
    }

    [Fact]
    public void ABigServerResultCanBeCancelledAndLeavesNoPartialResult()
    {
        using var cancel = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() =>
            _engine.Load(ServerRows(20_000), cancel.Token, rows => { if (rows >= 10_000) cancel.Cancel(); }, minFreeBytes: 0));

        Assert.Null(_engine.Result);
        Assert.ThrowsAny<Exception>(() => _engine.Run("select * from quaero_result_0"));
    }

    [Fact]
    public void ACsvNamedLikeAKeptResultGetsAnotherNameAndOpens()
    {
        _engine.Load(ServerRows(2), CancellationToken.None);
        var kept = _engine.KeepResult("result");

        var source = _engine.Open(WriteCsv("result.csv", "id\n7\n"));
        var result = _engine.Run($"select id from {source.Name}");

        Assert.Equal("result", kept);
        Assert.NotEqual(kept, source.Name);
        Assert.Equal(1, result.RowCount);
    }

    [Fact]
    public void AServerResultStopsBeforeTheMemoryIsFull()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            _engine.Load(ServerRows(6000), CancellationToken.None, minFreeBytes: long.MaxValue));

        Assert.Contains($"{5000:N0} rows", error.Message);
        Assert.Null(_engine.Result);
    }
}
