# Spoke-Quaero

Spoke-Quaero opens CSV and Excel files and lets you ask questions about them with SQL. It also runs SQL on database
servers. You see the answer in a grid and can save it as CSV or Excel.

*Quaero* is Latin for "I ask, I seek". The word "query" comes from it.

## Download

With [Roda](https://github.com/Erlbon/Roda), get Quaero on Roda's Spokes page. Start it with **CSV/SQL...** in the Tools
box of the Roda menu.

Without Roda:

1. Open the [latest release](https://github.com/Erlbon/Spoke-Quaero/releases/latest).
2. Download the file `Spoke-Quaero-<version>-win-x64.zip`.
3. Extract the zip to a folder of its own. There is no setup program.
4. Open `Quaero.exe` in that folder.

The smaller file, `Spoke-Quaero-<version>-win-x64-net10.zip`, is for Roda, which has .NET 10 for it.

## What it can do

- **Files:** open CSV, TSV, TXT and Excel files (`.xlsx`, `.xlsm`). Your SQL can join them with each other.
- **Servers:** SQL Server, Snowflake, Databricks, and other databases with an ODBC driver.
- **Results:** scroll through millions of rows, sort them, and save them as CSV, Excel or Parquet.
- **Your work:** tabs, `.sql` files, and a history of the last 500 runs.

Quaero does not change a CSV or Excel file that you open.

## What you need

- A PC with 64-bit Windows 10 or 11. The download has all that Quaero needs for files.
- For a server: its 64-bit ODBC driver, which you install yourself. [Work with a server](docs/SERVERS.md) has the links.

> [!WARNING]
> Keep **Allow changes** off unless you want to change a database. When it is on, SQL that changes or deletes data runs at
> once. Quaero does not ask first and has no undo. Only a backup of the database can bring the data back.

When **Allow changes** is off, Quaero runs only a query that reads. This check is not perfect: also use a sign-in that can
only read. [Read more](docs/SERVERS.md#queries-that-change-data).

## First steps

1. Press **Open...** and choose a CSV or Excel file. You can also drop the file on the window.
2. Look at the list on the left for the name of the table. The file `sales 2026.csv` is the table `sales_2026`.
3. Type a query in the box, for example `select * from sales_2026`.
4. Press **Run (F5)**. The answer shows in the grid.
5. To save the answer, press **Export...**.

| Keys | What they do |
|---|---|
| **F5** or **Ctrl+Enter** | Run the SQL, or only the part that you selected |
| **Ctrl+O** | Open a file |
| **Ctrl+S** | Save the SQL of this tab |
| **Ctrl+T** and **Ctrl+W** | Open a tab, close a tab |
| **Ctrl+Space** | Show a list of names and SQL words |

## Learn more

- [Files, queries and results](docs/FILES-AND-RESULTS.md): how files become tables, tabs, history, sorting and export.
- [Work with a server](docs/SERVERS.md): connections, drivers, sign-in, passwords, and queries that change data.
- [Quaero for developers](docs/DEVELOPING.md): the build, the tests and what was not tried.

## Help

Questions, bugs and ideas: [open an issue](https://github.com/Erlbon/Spoke-Quaero/issues). Do not put passwords or private
data in it.

To tell us about a security problem, follow the
[security page](https://github.com/Erlbon/.github/blob/main/SECURITY.md). Do not write about it in public.

## Licence

Apache License 2.0, see [LICENSE](LICENSE). For the parts that others made, see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
