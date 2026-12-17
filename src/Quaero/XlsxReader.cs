using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClosedXML.Excel;

namespace Quaero;

/// <summary>A column's DuckDB type; the values of a column are already converted to it (a long, a double, a DateTime, a bool or a string).</summary>
public enum SheetType { Whole, Number, Date, Bool, Text }

/// <summary>One sheet as a table: its column names and types, and its data rows below the header.</summary>
public sealed record SheetData(string Name, int HeaderRow, string[] Columns, SheetType[] Types, object?[][] Rows);

/// <summary>
/// 3365A, 3366A, 3367B, 3368B: reads every visible sheet of an .xlsx with ClosedXML. The header row is the first row with as
/// many filled cells as the widest row, so title and blank rows above it are dropped; a merged area is filled with its value
/// below the header; a column keeps one type, or becomes text when its cells mix kinds. A formula gives the value Excel saved.
/// </summary>
public static class XlsxReader
{
    public static IReadOnlyList<SheetData> Read(string path)
    {
        XLWorkbook book;
        try
        {
            // Excel keeps a file it has open locked for writing, so read it with sharing
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            book = new XLWorkbook(stream);
        }
        catch (Exception ex) when (ex is not FileNotFoundException)
        {
            throw new InvalidOperationException($"{Path.GetFileName(path)} is not a readable .xlsx file ({ex.Message.ReplaceLineEndings(" ")}).", ex);
        }
        using (book)
        {
            return book.Worksheets
                .Where(s => s.Visibility == XLWorksheetVisibility.Visible)
                .Select(ReadSheet)
                .OfType<SheetData>()
                .ToList();
        }
    }

    private static SheetData? ReadSheet(IXLWorksheet sheet)
    {
        var used = sheet.RangeUsed(XLCellsUsedOptions.Contents);
        if (used == null) return null;
        var top = used.FirstRow().RowNumber();
        var left = used.FirstColumn().ColumnNumber();
        var raw = new object?[used.RowCount()][];
        for (var r = 0; r < raw.Length; r++) raw[r] = new object?[used.ColumnCount()];
        foreach (var cell in sheet.CellsUsed(XLCellsUsedOptions.Contents))
            raw[cell.Address.RowNumber - top][cell.Address.ColumnNumber - left] = Plain(cell.Value);

        var filled = raw.Select(row => row.Count(v => v != null)).ToArray();
        var header = Array.IndexOf(filled, filled.Max());

        foreach (var merged in sheet.MergedRanges)
        {
            var first = merged.FirstCell().Address;
            var firstRow = first.RowNumber - top;
            var firstColumn = first.ColumnNumber - left;
            // a cell with content is always inside the used area, so a merged range that starts outside it has no value to spread
            if (firstRow < 0 || firstRow >= raw.Length || firstColumn < 0 || firstColumn >= raw[0].Length) continue;
            var value = raw[firstRow][firstColumn];
            if (value == null) continue;
            var lastRow = Math.Min(merged.LastRow().RowNumber() - top, raw.Length - 1);
            var lastColumn = Math.Min(merged.LastColumn().ColumnNumber() - left, raw[0].Length - 1);
            for (var r = Math.Max(firstRow, header + 1); r <= lastRow; r++)
                for (var c = firstColumn; c <= lastColumn; c++)
                    raw[r][c] ??= value;
        }

        var data = raw.Skip(header + 1).Where(row => row.Any(v => v != null)).ToArray();
        var keep = Enumerable.Range(0, raw[header].Length).Where(c => raw[header][c] != null || data.Any(row => row[c] != null)).ToArray();
        var names = new List<string>();
        foreach (var c in keep)
        {
            var title = raw[header][c]?.ToString()?.Trim() is { Length: > 0 } t ? t : $"column{c + 1}";
            names.Add(QueryEngine.UniqueName(title, names));
        }
        var types = keep.Select(c => TypeOf(data.Select(row => row[c]))).ToArray();
        var rows = data.Select(row => keep.Select((c, i) => Convert(row[c], types[i])).ToArray()).ToArray();
        return new SheetData(sheet.Name, top + header, names.ToArray(), types, rows);
    }

    private static object? Plain(XLCellValue value) => value.Type switch
    {
        XLDataType.Blank => null,
        XLDataType.Number => value.GetNumber(),
        XLDataType.Boolean => value.GetBoolean(),
        XLDataType.DateTime => value.GetDateTime(),
        XLDataType.Text => value.GetText() is { Length: > 0 } text ? text : null,
        _ => value.ToString(),
    };

    private static SheetType TypeOf(IEnumerable<object?> cells)
    {
        var values = cells.Where(v => v != null).ToList();
        if (values.Count == 0 || values.Any(v => v is string)) return SheetType.Text;
        if (values.All(v => v is double d && d == Math.Floor(d) && Math.Abs(d) < 9e15)) return SheetType.Whole;
        if (values.All(v => v is double)) return SheetType.Number;
        if (values.All(v => v is DateTime)) return SheetType.Date;
        if (values.All(v => v is bool)) return SheetType.Bool;
        return SheetType.Text;
    }

    private static object? Convert(object? value, SheetType type) => value switch
    {
        null => null,
        _ when type == SheetType.Whole => (long)(double)value,
        _ when type == SheetType.Text => value is DateTime d ? d.ToString("yyyy-MM-dd HH:mm:ss") : System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
        _ => value,
    };
}
