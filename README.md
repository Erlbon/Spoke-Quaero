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

## What it does (second slice, 17 Dec 2026): MSSQL and ODBC

- **Servers** on the left: New connection... saves a way into one database, as SQL Server, as an ODBC driver, or as a
  ready-made ODBC connection text. Every kind goes through ODBC, so nothing of Microsoft's, IBM's or Oracle's ships with
  Quaero: SQL Server uses Microsoft's "ODBC Driver 18 for SQL Server" (or 17), Netezza and Oracle use the driver IBM and
  Oracle make. The driver has to be installed on the PC, and be 64-bit; a missing one is named. A server with its own
  certificate needs "Trust the server's certificate" ticked.
- **Passwords** are kept in Windows' Credential Manager, never in a file. The rest of a connection is in
  `connections.json` under `Spoke-Quaero` in the user's Application Data folder; a `Pwd=` in an ODBC connection text is
  moved to the Credential Manager before it is saved.
- **Run on** chooses where the SQL runs: on the opened files (DuckDB), or on a server, in that server's own SQL. A
  server's rows are copied into DuckDB, so the grid and Export work as for a CSV. The fetch shows its row count and can be
  cancelled; it stops by itself, keeping nothing, when the PC has less than 1 GB of free memory left.
- **Keep as table...** keeps the last result as a table, which later queries on the files can join with the CSVs.
- **Read-only** is the default: a connection runs only a single select or with query, unless Allow changes is ticked in
  its settings. This is a look at the words of the SQL, not a parser; the real guard is a read-only login on the server.
- Opening a server in the list shows its tables and views; a double-click puts the name in the SQL.

Next slices: Snowflake and Databricks, then .xlsx in (Roda's roadmap, 3az).

## Build and test

```powershell
dotnet build Spoke-Quaero.slnx -p:Platform=x64
dotnet test  Spoke-Quaero.slnx -p:Platform=x64
```

Windows 10 or 11, 64-bit, .NET 10. DuckDB's native `duckdb.dll` alone is about 59 MB.
