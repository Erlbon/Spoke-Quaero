using System;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using Xunit;

namespace Quaero.Tests;

public sealed class XlsxTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quaero-tests-").FullName;
    private readonly QueryEngine _engine = new();

    public void Dispose()
    {
        _engine.Dispose();
        Directory.Delete(_dir, true);
    }

    private string Workbook(string name, Action<XLWorkbook> fill)
    {
        var path = Path.Combine(_dir, name);
        using var book = new XLWorkbook();
        fill(book);
        book.SaveAs(path);
        return path;
    }

    [Fact]
    public void EverySheetBecomesATableAndTheHeaderBelowATitleAndAMergedCellAreFound()
    {
        var path = Workbook("Sales 2026.xlsx", book =>
        {
            var q1 = book.Worksheets.Add("Q1");
            q1.Cell(1, 1).Value = "Sales, quarter 1";
            q1.Range(1, 1, 1, 3).Merge();
            q1.Cell(3, 1).Value = "group"; q1.Cell(3, 2).Value = "name"; q1.Cell(3, 3).Value = "amount";
            q1.Cell(4, 1).Value = "Fruit"; q1.Cell(4, 2).Value = "Ola"; q1.Cell(4, 3).Value = 12.5;
            q1.Cell(5, 2).Value = "Kari"; q1.Cell(5, 3).Value = 7;
            q1.Range(4, 1, 5, 1).Merge();
            book.Worksheets.Add("Other").Cell(1, 1).Value = "x";
            book.Worksheet("Other").Cell(2, 1).Value = 5;
            book.Worksheets.Add("Hidden").Cell(1, 1).Value = "h";
            book.Worksheet("Hidden").Cell(2, 1).Value = 1;
            book.Worksheet("Hidden").Visibility = XLWorksheetVisibility.Hidden;
            book.Worksheets.Add("Empty");
        });

        var sources = _engine.OpenFile(path, 0);
        var result = _engine.Run("select \"group\", name, amount from Sales_2026_Q1 order by name");

        Assert.Equal(new[] { "Sales_2026_Q1", "Sales_2026_Other" }, sources.Select(s => s.Name));
        Assert.Equal(new[] { "group", "name", "amount" }, result.Columns);
        var rows = _engine.GetRows(0, 10);
        Assert.Equal(new object?[] { "Fruit", "Kari", 7.0 }, rows[0]);
        Assert.Equal(new object?[] { "Fruit", "Ola", 12.5 }, rows[1]);
        _engine.Run("select x from Sales_2026_Other");
        Assert.Equal(5L, _engine.GetRows(0, 1)[0][0]);
    }

    [Fact]
    public void AMergedRangeWiderOrHigherThanTheDataDoesNotStopTheWorkbookFromOpening()
    {
        var path = Workbook("wide.xlsx", book =>
        {
            var s = book.Worksheets.Add("S");
            s.Range(1, 1, 1, 8).Merge();
            s.Cell(2, 1).Value = "a"; s.Cell(2, 2).Value = "b";
            s.Cell(3, 1).Value = 1; s.Cell(3, 2).Value = 2;
            s.Cell(4, 1).Value = "a note"; s.Range(4, 1, 6, 8).Merge();
        });

        _engine.OpenFile(path, 0);
        var result = _engine.Run("select a, b from wide_S order by a");

        Assert.Equal(new[] { "a", "b" }, result.Columns);
        Assert.Equal(2, result.RowCount);
    }

    [Fact]
    public void AColumnKeepsItsTypeAndAMixedColumnBecomesText()
    {
        var path = Workbook("t.xlsx", book =>
        {
            var s = book.Worksheets.Add("S");
            s.Cell(1, 1).Value = "n"; s.Cell(1, 2).Value = "day"; s.Cell(1, 3).Value = "mixed";
            s.Cell(2, 1).Value = 1; s.Cell(2, 2).Value = new DateTime(2026, 12, 17); s.Cell(2, 3).Value = 3;
            s.Cell(3, 1).Value = 2; s.Cell(3, 2).Value = new DateTime(2026, 12, 18); s.Cell(3, 3).Value = "tre";
        });

        _engine.OpenFile(path, 0);
        _engine.Run("select n + 1 as n1, year(day) as y, mixed from t_S order by n");

        Assert.Equal(new object?[] { 2L, 2026L, "3" }, _engine.GetRows(0, 1)[0]);
    }

    [Fact]
    public void ANonWorkbookAnOldXlsAndAWorkbookTooBigForTheFreeMemoryAreRefusedWithWhatToDo()
    {
        var broken = Path.Combine(_dir, "broken.xlsx");
        File.WriteAllText(broken, "not a zip at all");
        var old = Path.Combine(_dir, "old.xls");
        File.WriteAllText(old, "x");
        var fine = Workbook("fine.xlsx", book => book.Worksheets.Add("S").Cell(1, 1).Value = "a");

        Assert.Contains("not a readable .xlsx", Assert.Throws<InvalidOperationException>(() => _engine.OpenFile(broken, 0)).Message);
        Assert.Contains("save it as .xlsx", Assert.Throws<InvalidOperationException>(() => _engine.OpenFile(old, 0)).Message);
        Assert.Contains("free memory", Assert.Throws<InvalidOperationException>(() => _engine.OpenFile(fine, long.MaxValue / 2)).Message);
        Assert.Empty(_engine.Sources);
    }

    [Fact]
    public void AWorkbookCanBeReadWhileExcelHasItOpenAndJoinsWithACsv()
    {
        var path = Workbook("people.xlsx", book =>
        {
            var s = book.Worksheets.Add("S");
            s.Cell(1, 1).Value = "id"; s.Cell(1, 2).Value = "name";
            s.Cell(2, 1).Value = 1; s.Cell(2, 2).Value = "Ola";
        });
        var csv = Path.Combine(_dir, "orders.csv");
        File.WriteAllText(csv, "person,total\n1,99\n");

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            _engine.OpenFile(path, 0);
        }
        _engine.OpenFile(csv);
        _engine.Run("select name, total from people_S join orders on id = person");

        Assert.Equal(new object?[] { "Ola", 99L }, _engine.GetRows(0, 1)[0]);
    }
}
