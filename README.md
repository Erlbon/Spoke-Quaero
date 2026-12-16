# Spoke-Quaero

The CSV and SQL client for [Roda](https://github.com/Erlbon/Roda): open a CSV file, query it with SQL, see the result
in a grid, export it to CSV or Excel. *Quaero* is Latin for "I ask, I seek", the word "query" comes from. Like every
Roda Spoke, it has a repository and a licence of its own: Apache 2.0.

It is a program of its own: it runs with or without Roda. In Roda it is a part on the Spokes page, fetched from this
repository's release (`Spoke-Quaero-<version>-win-x64.zip`, made by `pack.ps1`), and "CSV/SQL..." in the Roda menu's
Tools box starts it. The decisions
behind it are in Roda's `docs/ROADMAP.md`, section 3az (cards 3320-3329).

## What it does (first slice, 16 Dec 2026)

- **Open** a CSV with Open..., by dropping it on the window, or on the command line (`Quaero.exe file.csv ...`). The
  file is read where it lies by [DuckDB](https://duckdb.org) and never changed. Each file gets a short table name from
  its file name (`sales 2026.csv` is `sales_2026`); a quoted path in the SQL works too. A file in the Windows code page
  (Excel's "CSV (semicolon delimited)") is read as Latin-1; a file DuckDB's strict reader refuses (mixed line endings)
  is read in DuckDB's lenient mode.
- **SQL** in the middle: F5 or Ctrl+Enter runs it (only the selected part, when something is selected). Any DuckDB SQL
  works, joins between files included. A statement that returns no rows (`create view ...`) runs and says Done.
- **The grid** fetches rows as you scroll: the status line gives the full count, every row can be reached, and only
  the last pages are held (2 million rows: about 300 MB in all, counted in under a second on the build PC). Sorting is
  done in the SQL (`order by`); the grid's own column sorting is off, since it would read every row. Numbers and dates
  are shown as Windows' language writes them.
- **Export...** writes all rows of the result: CSV (separator beside the button, and the decimal sign: those of the
  CSV the query read, otherwise the user's Windows settings; a comma-separated file always gets a decimal point), or
  Excel (.xlsx, up to Excel's 1,048,575 rows; a larger result
  is refused with the reason).

Next slices: MSSQL and ODBC (Netezza, Oracle), then Snowflake and Databricks, then .xlsx in (Roda's roadmap, 3az).

## Build and test

```powershell
dotnet build Spoke-Quaero.slnx -p:Platform=x64
dotnet test  Spoke-Quaero.slnx -p:Platform=x64
```

Windows 10 or 11, 64-bit, .NET 10. DuckDB's native `duckdb.dll` alone is about 59 MB.
