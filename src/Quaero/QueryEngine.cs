using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using DuckDB.NET.Data;

namespace Quaero;

/// <summary>An opened CSV: the short name the SQL uses for it (3323A), its file, its separator and its decimal sign.</summary>
public sealed record CsvSource(string Name, string Path, char Separator, char DecimalSign);

/// <summary>What the last query gave: its columns and row count, or no columns for a statement that returns no rows.</summary>
public sealed record QueryResult(IReadOnlyList<string> Columns, long RowCount, TimeSpan Elapsed);

/// <summary>
/// One in-memory DuckDB with each opened CSV as a view over the file, so the CSV is read in place and never changed.
/// A query's result is kept in a temporary table, which the grid reads page by page (3325A) and export writes whole.
/// </summary>
public sealed class QueryEngine : IDisposable
{
    /// <summary>Excel's sheet holds 1,048,576 rows; one is the header.</summary>
    public const int XlsxMaxRows = 1_048_575;

    private const string ResultTable = "quaero_result";
    private readonly DuckDBConnection _db = new("DataSource=:memory:");
    private readonly List<CsvSource> _sources = new();

    public QueryEngine() => _db.Open();

    public IReadOnlyList<CsvSource> Sources => _sources;

    public QueryResult? Result { get; private set; }

    /// <summary>Opens a CSV under a short table name; a file opened before keeps its name.</summary>
    public CsvSource Open(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        var known = _sources.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known;

        var name = UniqueName(TableName(System.IO.Path.GetFileNameWithoutExtension(path)), _sources.Select(s => s.Name));
        var args = Literal(path) + (IsUtf8(path) ? "" : ", encoding = 'latin-1'");
        string? delimiter;
        try
        {
            delimiter = Scalar($"SELECT Delimiter FROM sniff_csv({args})") as string;
        }
        catch (DuckDBException)
        {
            // DuckDB's strict reader refuses files it can still read, such as one with mixed line endings
            args += ", strict_mode = false";
            delimiter = Scalar($"SELECT Delimiter FROM sniff_csv({args})") as string;
        }
        var separator = string.IsNullOrEmpty(delimiter) ? ',' : delimiter[0];
        // DuckDB's sniffer does not look for a decimal comma, so 12,5 would come in as text: count the number columns both ways
        var decimalSign = '.';
        if (separator != ',' && NumberColumns($"{args}, decimal_separator = ','") > NumberColumns(args))
        {
            args += ", decimal_separator = ','";
            decimalSign = ',';
        }
        Execute($"CREATE VIEW {Quote(name)} AS SELECT * FROM read_csv({args})");
        var source = new CsvSource(name, path, separator, decimalSign);
        _sources.Add(source);
        return source;
    }

    /// <summary>
    /// Runs the SQL. A query's rows go into the result table; a statement that is not a query (CREATE VIEW, SET, several
    /// statements at once) cannot be wrapped that way, so it runs as written and gives a result with no columns.
    /// </summary>
    public QueryResult Run(string sql)
    {
        sql = sql.Trim().TrimEnd(';').TrimEnd();
        var started = DateTime.UtcNow;
        Result = null;
        Execute($"DROP TABLE IF EXISTS {ResultTable}");
        try
        {
            Execute($"CREATE TEMP TABLE {ResultTable} AS {sql}");
        }
        catch (DuckDBException)
        {
            Execute(sql);
            return Result = new QueryResult(Array.Empty<string>(), 0, DateTime.UtcNow - started);
        }

        var columns = new List<string>();
        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = $"SELECT * FROM {ResultTable} LIMIT 0";
            using var reader = cmd.ExecuteReader();
            for (var i = 0; i < reader.FieldCount; i++) columns.Add(reader.GetName(i));
        }
        var count = Convert.ToInt64(Scalar($"SELECT count(*) FROM {ResultTable}"));
        return Result = new QueryResult(columns, count, DateTime.UtcNow - started);
    }

    /// <summary>Rows <paramref name="offset"/> to offset+count of the last result, in the query's order.</summary>
    public object?[][] GetRows(long offset, int count)
    {
        // A temporary table's rowid follows the order rows went in, so a rowid range is a page without OFFSET's rescan.
        var rows = new List<object?[]>(count);
        using var cmd = _db.CreateCommand();
        cmd.CommandText = $"SELECT * FROM {ResultTable} WHERE rowid >= {offset} AND rowid < {offset + count} ORDER BY rowid";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var row = new object?[reader.FieldCount];
            for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows.ToArray();
    }

    /// <summary>The opened CSVs the SQL names, by table name or by path.</summary>
    public IEnumerable<CsvSource> SourcesUsedBy(string sql) =>
        _sources.Where(s => Regex.IsMatch(sql, $@"(?<!\w){Regex.Escape(s.Name)}(?!\w)", RegexOptions.IgnoreCase)
                            || sql.Contains(s.Path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 3327C for the separator and the decimal sign alike: what the CSVs the query read have when they agree, else
    /// Windows' own (the list separator, the decimal sign), else <paramref name="fallback"/>.
    /// </summary>
    public static char SourcesElseWindows(IEnumerable<char> used, string windows, char fallback)
    {
        var distinct = used.Distinct().ToList();
        if (distinct.Count == 1) return distinct[0];
        return windows.Length == 1 ? windows[0] : fallback;
    }

    public char SeparatorFor(string sql) =>
        SourcesElseWindows(SourcesUsedBy(sql).Select(s => s.Separator), CultureInfo.CurrentCulture.TextInfo.ListSeparator, ',');

    public char DecimalSignFor(string sql) =>
        SourcesElseWindows(SourcesUsedBy(sql).Select(s => s.DecimalSign), CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, '.');

    /// <summary>Writes the result; a decimal comma is never written into a comma-separated file, where it would split the number.</summary>
    public void ExportCsv(string path, char separator, char decimalSign)
    {
        // DuckDB's CSV writer has no decimal sign option, so a decimal comma is written by turning those columns into text
        var columns = "*";
        if (decimalSign == ',' && separator != ',')
        {
            var parts = new List<string>();
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"DESCRIBE {ResultTable}";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var column = Quote(reader.GetString(0));
                parts.Add(IsFractional(reader.GetString(1)) ? $"replace(CAST({column} AS VARCHAR), '.', ',') AS {column}" : column);
            }
            columns = string.Join(", ", parts);
        }
        Execute($"COPY (SELECT {columns} FROM {ResultTable} ORDER BY rowid) TO {Literal(path)} " +
                $"(FORMAT csv, HEADER, DELIMITER {Literal(separator.ToString())})");
    }

    private static bool IsFractional(string type) =>
        type is "DOUBLE" or "FLOAT" or "REAL" || type.StartsWith("DECIMAL", StringComparison.Ordinal);

    private int NumberColumns(string readArgs)
    {
        try
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"DESCRIBE SELECT * FROM read_csv({readArgs})";
            using var reader = cmd.ExecuteReader();
            var count = 0;
            while (reader.Read()) if (IsFractional(reader.GetString(1))) count++;
            return count;
        }
        catch (DuckDBException)
        {
            return 0;
        }
    }

    public void ExportXlsx(string path)
    {
        var result = Result ?? throw new InvalidOperationException("There is no result to export.");
        if (result.RowCount > XlsxMaxRows)
            throw new InvalidOperationException(
                $"An Excel sheet holds at most {XlsxMaxRows:N0} rows; this result has {result.RowCount:N0}. Export it as CSV instead.");

        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add("Result");
        for (var c = 0; c < result.Columns.Count; c++) sheet.Cell(1, c + 1).Value = result.Columns[c];
        sheet.Row(1).Style.Font.Bold = true;

        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = $"SELECT * FROM {ResultTable} ORDER BY rowid";
            using var reader = cmd.ExecuteReader();
            var r = 2;
            while (reader.Read())
            {
                for (var c = 0; c < reader.FieldCount; c++)
                    sheet.Cell(r, c + 1).Value = reader.IsDBNull(c) ? Blank.Value : CellValue(reader.GetValue(c));
                r++;
            }
        }
        sheet.SheetView.FreezeRows(1);
        book.SaveAs(path);
    }

    private static XLCellValue CellValue(object value) => value switch
    {
        string s => s,
        bool b => b,
        DateTime d => d,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        TimeSpan t => t,
        TimeOnly t => t.ToTimeSpan(),
        sbyte or byte or short or ushort or int or uint or float or double => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        // Excel keeps 15 digits, so larger whole numbers (DuckDB's sum() gives 128-bit ones) and decimals stay text
        long l => Whole(l),
        ulong u => Whole(u),
        Int128 i => Whole(i),
        decimal m => Math.Abs(m) < 1e15m ? (double)m : m.ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    private static XLCellValue Whole(Int128 value) =>
        Int128.Abs(value) < 1_000_000_000_000_000 ? (double)value : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether the file's first megabyte is UTF-8. Excel's "CSV (semicolon delimited)" saves in the Windows code page
    /// (Windows-1252 on a Norwegian PC), which DuckDB reads as Latin-1: the same letters, æøå included, except the few
    /// signs Windows-1252 puts in 0x80-0x9F (€, curly quotes), which DuckDB's offline encodings do not have.
    /// </summary>
    public static bool IsUtf8(string path)
    {
        const int limit = 1 << 20;
        var buffer = new byte[limit];
        int read;
        using (var file = File.OpenRead(path)) read = file.ReadAtLeast(buffer, limit, throwOnEndOfStream: false);
        var end = read;
        if (read == limit)
        {
            // the cut may split a letter: drop its continuation bytes and the lead byte before them
            while (end > 0 && (buffer[end - 1] & 0xC0) == 0x80) end--;
            if (end > 0 && buffer[end - 1] >= 0xC0) end--;
        }
        return System.Text.Unicode.Utf8.IsValid(buffer.AsSpan(0, end));
    }

    /// <summary>3323A: spaces, dots and every other sign become _; a name may not start with a digit.</summary>
    public static string TableName(string fileStem)
    {
        var sb = new StringBuilder();
        foreach (var ch in fileStem) sb.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        var name = sb.ToString();
        if (name.Length == 0) return "csv";
        return char.IsDigit(name[0]) ? "_" + name : name;
    }

    public static string UniqueName(string name, IEnumerable<string> taken)
    {
        var set = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        if (!set.Contains(name)) return name;
        for (var n = 2; ; n++)
            if (!set.Contains($"{name}_{n}")) return $"{name}_{n}";
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static string Literal(string text) => "'" + text.Replace("'", "''") + "'";

    private void Execute(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _db.Dispose();
}
