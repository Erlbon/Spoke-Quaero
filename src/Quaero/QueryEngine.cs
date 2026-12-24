using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ClosedXML.Excel;
using DuckDB.NET.Data;

namespace Quaero;

/// <summary>
/// An opened CSV or one sheet of an .xlsx: the short name the SQL uses for it (3323A), its file, and for a CSV its separator
/// and its decimal sign (a sheet has neither).
/// </summary>
public sealed record CsvSource(string Name, string Path, char? Separator, char? DecimalSign);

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

    private readonly Dictionary<int, QueryResult?> _results = new();
    private readonly DuckDBConnection _db = new("DataSource=:memory:");
    private readonly List<CsvSource> _sources = new();

    public QueryEngine() => _db.Open();

    private readonly List<string> _kept = new();

    public IReadOnlyList<CsvSource> Sources => _sources;

    public IReadOnlyList<string> KeptTables => _kept;

    /// <summary>3370B: each tab has its own result, kept in its own table; the slot names the tab whose result the members below use.</summary>
    public int Slot { get; set; }

    private string ResultTable => $"quaero_result_{Slot}";

    public QueryResult? Result
    {
        get => _results.GetValueOrDefault(Slot);
        private set => _results[Slot] = value;
    }

    /// <summary>Frees a closed tab's result.</summary>
    public void DropResult(int slot)
    {
        Execute($"DROP TABLE IF EXISTS quaero_result_{slot}");
        _results.Remove(slot);
    }

    private IEnumerable<string> TakenNames() => _sources.Select(s => s.Name).Concat(_kept);

    /// <summary>Opens a CSV under a short table name; a file opened before keeps its name.</summary>
    public CsvSource Open(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        var known = _sources.FirstOrDefault(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));
        if (known != null) return known;

        var name = UniqueName(TableName(System.IO.Path.GetFileNameWithoutExtension(path)), TakenNames());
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

    /// <summary>Opens a CSV, or an .xlsx as one table per sheet (3366A); an old .xls is refused with what to do instead.</summary>
    public IReadOnlyList<CsvSource> OpenFile(string path, long minFreeBytes = 1L << 30)
    {
        var extension = System.IO.Path.GetExtension(path);
        if (extension.Equals(".xls", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Old .xls files cannot be read. Open the file in Excel, save it as .xlsx, and open that.");
        return extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) || extension.Equals(".xlsm", StringComparison.OrdinalIgnoreCase)
            ? OpenWorkbook(path, minFreeBytes)
            : new[] { Open(path) };
    }

    private IReadOnlyList<CsvSource> OpenWorkbook(string path, long minFreeBytes)
    {
        path = System.IO.Path.GetFullPath(path);
        var known = _sources.Where(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (known.Count > 0) return known;

        // ClosedXML holds the whole workbook in memory, and a sheet takes many times the size of its file
        if (FreeMemoryBytes() < (ulong)minFreeBytes + 10UL * (ulong)new FileInfo(path).Length)
            throw new InvalidOperationException(
                "Opening this workbook needs more free memory than the PC has left. Close other programs, or save the sheet you need as CSV.");
        var sheets = XlsxReader.Read(path);
        if (sheets.Count == 0)
            throw new InvalidOperationException($"{System.IO.Path.GetFileName(path)} has no visible sheet with data.");

        var stem = TableName(System.IO.Path.GetFileNameWithoutExtension(path));
        var opened = new List<CsvSource>();
        foreach (var sheet in sheets)
        {
            var name = UniqueName(TableName($"{stem}_{sheet.Name}"), TakenNames());
            Execute($"CREATE TABLE {Quote(name)} ({string.Join(", ", sheet.Columns.Select((c, i) => $"{Quote(c)} {DuckType(sheet.Types[i])}"))})");
            using (var appender = _db.CreateAppender(name))
            {
                foreach (var cells in sheet.Rows)
                {
                    var row = appender.CreateRow();
                    foreach (var cell in cells)
                    {
                        switch (cell)
                        {
                            case null: row.AppendNullValue(); break;
                            case long l: row.AppendValue(l); break;
                            case double d: row.AppendValue(d); break;
                            case DateTime t: row.AppendValue(t); break;
                            case bool b: row.AppendValue(b); break;
                            default: row.AppendValue((string)cell); break;
                        }
                    }
                    row.EndRow();
                }
            }
            var source = new CsvSource(name, path, null, null);
            _sources.Add(source);
            opened.Add(source);
        }
        return opened;
    }

    private static string DuckType(SheetType type) => type switch
    {
        SheetType.Whole => "BIGINT",
        SheetType.Number => "DOUBLE",
        SheetType.Date => "TIMESTAMP",
        SheetType.Bool => "BOOLEAN",
        _ => "VARCHAR",
    };

    /// <summary>
    /// Runs the SQL. A query's rows go into the result table; a statement that is not a query (CREATE VIEW, SET, several
    /// statements at once) cannot be wrapped that way, so it runs as written and gives a result with no columns.
    /// </summary>
    public QueryResult Run(string sql, CancellationToken cancel = default)
    {
        sql = sql.Trim().TrimEnd(';').TrimEnd();
        var started = DateTime.UtcNow;
        Result = null;
        Execute($"DROP TABLE IF EXISTS {ResultTable}");
        try
        {
            Execute($"CREATE TEMP TABLE {ResultTable} AS {sql}", cancel);
        }
        catch (DuckDBException) when (!cancel.IsCancellationRequested)
        {
            Execute(sql, cancel);
            return Result = new QueryResult(Array.Empty<string>(), 0, DateTime.UtcNow - started);
        }
        catch (DuckDBException) // 3375A: stopped by the Cancel button
        {
            Execute($"DROP TABLE IF EXISTS {ResultTable}");
            throw new OperationCanceledException(cancel);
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

    /// <summary>
    /// Runs the SQL on a server and copies its rows into the result table (3350A), so the grid and export work as for a CSV.
    /// <paramref name="progress"/> gets the row count every few thousand rows (3355C).
    /// </summary>
    public QueryResult RunServer(ServerConnection server, string? password, string sql, CancellationToken cancel, Action<long>? progress = null)
    {
        if (!server.AllowChanges && !ReadOnlyGuard.IsReadOnly(sql))
            throw new InvalidOperationException(
                "This connection is read-only, and Quaero runs only a single select or with query on it. Allow changes in the connection's settings to run this.");
        using var connection = server.Open(password);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 0;
        using var registration = cancel.Register(cmd.Cancel);
        using var reader = cmd.ExecuteReader();
        var result = Load(reader, cancel, progress);
        Finish(reader, cancel);
        return result;
    }

    /// <summary>
    /// Lets the server run the statements after the first answer to their end. Their rows are not kept, but an error in one of
    /// them shows up only here.
    /// </summary>
    public static void Finish(DbDataReader reader, CancellationToken cancel)
    {
        try
        {
            while (reader.NextResult()) cancel.ThrowIfCancellationRequested();
        }
        catch (DbException ex) when (!cancel.IsCancellationRequested)
        {
            throw new InvalidOperationException($"A later statement failed: {ex.Message} The statements before it can be done already.", ex);
        }
    }

    /// <summary>Copies a reader's rows into the result table; stops, and keeps nothing, on cancel or when the PC has less than <paramref name="minFreeBytes"/> of free memory left (3355C).</summary>
    public QueryResult Load(DbDataReader reader, CancellationToken cancel, Action<long>? progress = null, long minFreeBytes = 1L << 30)
    {
        var started = DateTime.UtcNow;
        Result = null;
        Execute($"DROP TABLE IF EXISTS {ResultTable}");
        if (reader.FieldCount == 0) return Result = new QueryResult(Array.Empty<string>(), 0, DateTime.UtcNow - started);

        var schema = reader.GetSchemaTable()!;
        var names = new List<string>();
        var kinds = new List<ColumnKind>();
        var definitions = new List<string>();
        for (var c = 0; c < reader.FieldCount; c++)
        {
            var name = UniqueName(reader.GetName(c) is { Length: > 0 } n ? n : $"column{c + 1}", names);
            var row = schema.Rows[c];
            var (type, kind) = ColumnFor(reader.GetFieldType(c), row["NumericPrecision"] as short?, row["NumericScale"] as short?);
            names.Add(name);
            kinds.Add(kind);
            definitions.Add($"{Quote(name)} {type}");
        }
        Execute($"CREATE TEMP TABLE {ResultTable} ({string.Join(", ", definitions)})");

        long count = 0;
        try
        {
            using (var appender = _db.CreateAppender("temp", "main", ResultTable))
            {
                while (reader.Read())
                {
                    cancel.ThrowIfCancellationRequested();
                    var row = appender.CreateRow();
                    for (var c = 0; c < kinds.Count; c++)
                    {
                        if (reader.IsDBNull(c)) row.AppendNullValue();
                        else Append(row, reader.GetValue(c), kinds[c]);
                    }
                    row.EndRow();
                    if (++count % 5000 != 0) continue;
                    progress?.Invoke(count);
                    if (FreeMemoryBytes() < (ulong)minFreeBytes)
                        throw new InvalidOperationException(
                            $"Stopped after {count:N0} rows: the PC's free memory is nearly used up. Add a where or a top to the query, or export it from the server's own tools.");
                }
            }
        }
        catch
        {
            Execute($"DROP TABLE IF EXISTS {ResultTable}");
            throw;
        }
        return Result = new QueryResult(names, count, DateTime.UtcNow - started);
    }

    private enum ColumnKind { Bool, Short, Int, Long, Float, Double, Decimal, DecimalAsDouble, DateTime, Text }

    private static (string Type, ColumnKind Kind) ColumnFor(Type type, short? precision, short? scale)
    {
        if (type == typeof(bool)) return ("BOOLEAN", ColumnKind.Bool);
        if (type == typeof(byte) || type == typeof(short)) return ("SMALLINT", ColumnKind.Short);
        if (type == typeof(int)) return ("INTEGER", ColumnKind.Int);
        if (type == typeof(long)) return ("BIGINT", ColumnKind.Long);
        if (type == typeof(float)) return ("FLOAT", ColumnKind.Float);
        if (type == typeof(double)) return ("DOUBLE", ColumnKind.Double);
        if (type == typeof(DateTime)) return ("TIMESTAMP", ColumnKind.DateTime);
        if (type == typeof(decimal))
            // an unbounded number (Oracle's NUMBER with no precision) comes as a double; the rest keep every digit
            return precision is > 0 and <= 38 && scale is >= 0 && scale <= precision
                ? ($"DECIMAL({precision},{scale})", ColumnKind.Decimal)
                : ("DOUBLE", ColumnKind.DecimalAsDouble);
        return ("VARCHAR", ColumnKind.Text);
    }

    private static void Append(IDuckDBAppenderRow row, object value, ColumnKind kind)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (kind)
        {
            case ColumnKind.Bool: row.AppendValue(Convert.ToBoolean(value, inv)); break;
            case ColumnKind.Short: row.AppendValue(Convert.ToInt16(value, inv)); break;
            case ColumnKind.Int: row.AppendValue(Convert.ToInt32(value, inv)); break;
            case ColumnKind.Long: row.AppendValue(Convert.ToInt64(value, inv)); break;
            case ColumnKind.Float: row.AppendValue(Convert.ToSingle(value, inv)); break;
            case ColumnKind.Double:
            case ColumnKind.DecimalAsDouble: row.AppendValue(Convert.ToDouble(value, inv)); break;
            case ColumnKind.Decimal: row.AppendValue(Convert.ToDecimal(value, inv)); break;
            case ColumnKind.DateTime: row.AppendValue(Convert.ToDateTime(value, inv)); break;
            default: row.AppendValue(value is byte[] bytes ? "0x" + Convert.ToHexString(bytes) : Convert.ToString(value, inv) ?? ""); break;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    private static ulong FreeMemoryBytes()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.AvailPhys : ulong.MaxValue;
    }

    /// <summary>3351B: keeps the last result as a table of its own, so later queries can join it with the CSVs.</summary>
    public string KeepResult(string requestedName)
    {
        if (Result is null) throw new InvalidOperationException("There is no result to keep.");
        var name = UniqueName(TableName(requestedName), TakenNames());
        Execute($"CREATE TABLE {Quote(name)} AS SELECT * FROM {ResultTable} ORDER BY rowid");
        _kept.Add(name);
        return name;
    }

    /// <summary>
    /// 3374A: puts the whole result in the order of one column (nulls last, ties in their former order). The result table is
    /// rebuilt in that order, so the grid's pages, Keep and Export all follow the order shown.
    /// </summary>
    public void SortResult(int column, bool descending, CancellationToken cancel = default, long minFreeBytes = 1L << 30)
    {
        var result = Result ?? throw new InvalidOperationException("There is no result to sort.");
        if (FreeMemoryBytes() < (ulong)minFreeBytes)
            throw new InvalidOperationException(
                "Sorting needs more free memory than the PC has left. Close other programs, or write the order in the SQL.");
        var sorted = $"{ResultTable}_sorted";
        Execute($"DROP TABLE IF EXISTS {sorted}");
        try
        {
            Execute($"CREATE TEMP TABLE {sorted} AS SELECT * FROM {ResultTable} " +
                    $"ORDER BY {Quote(result.Columns[column])} {(descending ? "DESC" : "ASC")} NULLS LAST, rowid", cancel);
        }
        catch (DuckDBException) when (cancel.IsCancellationRequested)
        {
            Execute($"DROP TABLE IF EXISTS {sorted}");
            throw new OperationCanceledException(cancel);
        }
        Execute($"DROP TABLE {ResultTable}");
        Execute($"ALTER TABLE {sorted} RENAME TO {ResultTable}");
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
        SourcesElseWindows(SourcesUsedBy(sql).Select(s => s.Separator).OfType<char>(), CultureInfo.CurrentCulture.TextInfo.ListSeparator, ',');

    public char DecimalSignFor(string sql) =>
        SourcesElseWindows(SourcesUsedBy(sql).Select(s => s.DecimalSign).OfType<char>(), CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, '.');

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

    /// <summary>3684B: writes the result as Parquet, in the order shown.</summary>
    public void ExportParquet(string path) =>
        Execute($"COPY (SELECT * FROM {ResultTable} ORDER BY rowid) TO {Literal(path)} (FORMAT parquet)");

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

    private void Execute(string sql, CancellationToken cancel = default)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        using var registration = cancel.Register(cmd.Cancel);
        cmd.ExecuteNonQuery();
    }

    /// <summary>3373A: the columns of an opened file, sheet or kept result, with DuckDB's type names.</summary>
    public IReadOnlyList<(string Name, string Type)> ColumnsOf(string table)
    {
        var columns = new List<(string, string)>();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = $"DESCRIBE {Quote(table)}";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) columns.Add((reader.GetString(0), reader.GetString(1)));
        return columns;
    }

    private object? Scalar(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _db.Dispose();
}
