# Spoke-Quaero

The CSV and SQL client for [Roda](https://github.com/Erlbon/Roda): open a CSV file, query it with SQL, see the result
in a grid, export it to CSV or Excel. It also reads Excel files and queries Snowflake, Databricks, SQL Server and other
ODBC databases. *Quaero* is Latin for "I ask, I seek", the word "query" comes from. Like every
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
- **Save for an AI tool...** writes all rows of the result to a file in a folder you pick, CSV or Parquet (chosen in the
  box beside it), and puts the file's path on the clipboard, to give to an AI tool. A CSV file always has a comma and
  a decimal point.
- **Keep as table...** keeps the last result as a table, which later queries on the files can join with the CSVs.
- **Read-only** is the default: a connection runs only a single select or with query, unless Allow changes is ticked in
  its settings. This is a look at the words of the SQL, not a parser; the real guard is a read-only login on the server.
- Opening a server in the list shows its tables and views; a double-click puts the name in the SQL.

## What it does (third slice, 17 Dec 2026): Excel files, Snowflake and Databricks

- **Excel in.** Open... also takes `.xlsx` and `.xlsm` files: every visible sheet becomes a table, named from the file and
  the sheet (sheet `Q1` of `Sales.xlsx` is `Sales_Q1`). The header is the first row with as many filled cells as the
  widest row, so a title above it is skipped. A merged cell's value fills the whole merged area below the header. A
  column of numbers, dates or yes/no values keeps that type; a column that mixes kinds is text. A formula gives the
  value Excel last saved. The file is read with sharing, so it can stay open in Excel. A workbook is read into memory
  first, so one too big for the PC's free memory is refused, with a hint to save the sheet as CSV. Old `.xls` files are
  not read: save them as `.xlsx`.
- **Snowflake and Databricks** are connection kinds of their own, both through the maker's ODBC driver (Snowflake ODBC
  4.x, Databricks ODBC Driver), so nothing of theirs ships with Quaero. A missing driver is named, and the dialog has a
  "Get the driver..." button to its download page. Snowflake takes the account and, if wanted, database, schema,
  warehouse and role, and signs in with a user name and password or in your browser. Databricks takes the host and the
  HTTP path and, if wanted, catalog and schema, and signs in with an access token or in your browser. Passwords and
  tokens go to the Credential Manager. A browser sign-in is not remembered by Quaero: for Databricks it asks the driver
  not to keep one; Snowflake's driver may keep its own, and no setting to stop that was found. Not tried against a real
  account: none was available on the build PC.
- **Microsoft Entra ID** sign-in in the browser is an extra choice on the SQL Server kind (Azure SQL); Microsoft's ODBC
  driver does the sign-in. Not tried against Azure.
- **Sign-in through the command-line tools** is a third choice for both services. Databricks: Quaero runs
  `databricks auth token` for the host each time it connects and hands the token to the driver; you sign in to the CLI
  first (`databricks auth login`). Snowflake: you give the name of a connection in the Snowflake CLI's
  `connections.toml`, and Quaero reads it each time it connects. Quaero keeps no token and copies no password. Not tried
  against a real account.
- **The look** follows Roda's design rules: Jost, cut corners, raised buttons and thin double lines.

Command-line tools that go with these services (not part of Quaero, installed by the user):
[Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli),
[Databricks CLI](https://docs.databricks.com/aws/en/dev-tools/cli/install),
[Snowflake CLI](https://github.com/snowflakedb/snowflake-cli/releases) and
[SnowSQL](https://docs.snowflake.com/en/user-guide/snowsql-install-config). The drivers:
[Snowflake ODBC](https://docs.snowflake.com/en/developer-guide/odbc/odbc-download),
[Databricks ODBC](https://docs.databricks.com/aws/en/integrations/odbc/download).

## What it does (fourth slice, 17 Dec 2026): tabs, history and columns

- **Tabs.** Each query tab has its own SQL, its own target (the files or a server) and its own result. Ctrl+T opens a
  tab, Ctrl+W closes one, and closing a tab frees its result. Quaero keeps the tabs and their SQL in its own folder in
  Application Data and brings them back at the next start; results are not kept.
- **SQL files.** Open..., a drop on the window and the command line take `.sql` files: a file opens as a tab named after
  it, with a dot in front when changed. Save SQL... (Ctrl+S) writes the tab to its file, and asks for one the first time.
  Closing a changed file's tab asks whether to save.
- **History...** lists the last 500 runs, newest first: when, where, how many rows and how long, or the error. Use puts
  the SQL back in the box; Clear history empties the list. It is a file on this PC only (`history.json`, next to
  `connections.json`), and it holds the SQL as you wrote it.
- **The tree goes down to columns.** A table, view, file, sheet or kept result opens to its columns and their types; a
  double-click on a column puts its name in the SQL.
- **Cancel** shows for every run now, and stops a long query on the files as well as a server fetch.
- **Progress.** Every process that takes time (opening a file, a run, a fetch, reading a server's tables or columns, an
  export) shows a moving bar and the elapsed time in the status line.

Not tried: reading a server's columns against a real server.

## What it does (fifth slice, 17 Dec 2026): a better SQL box, and sorting

- **The SQL box** shows line numbers and colours: keywords blue, strings green, numbers brown, comments grey. It is
  [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT licence).
- **Completion.** After three letters of a word, or at Ctrl+Space, a list offers the names of the opened files, sheets
  and kept results, their columns, the server tables and columns you have already opened in the tree, and SQL words.
  Enter or Tab takes one. It never asks a server by itself: a server's names appear once you have opened them in the
  tree.
- **Sorting.** A click on a column header sorts the whole result by that column, a second click flips it; empty values
  come last. Keep as table and Export follow the order shown. Sorting copies the result, so it is refused, with a hint
  to write the order in the SQL, when the PC has less than 1 GB of free memory.

Matching brackets (sixth slice): with the caret next to a bracket, it and its partner are shaded. Brackets inside strings and comments count like any other. Not tried by hand: the colours, the completion list and the shading.

## Build and test

```powershell
dotnet build Spoke-Quaero.slnx -p:Platform=x64
dotnet test  Spoke-Quaero.slnx -p:Platform=x64
```

Windows 10 or 11, 64-bit, .NET 10. DuckDB's native `duckdb.dll` alone is about 59 MB.
