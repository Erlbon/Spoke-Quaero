# Spoke-Quaero for developers

Back to the [README](../README.md).

Quaero is a program of its own: it runs with or without Roda. Roda gets it from the release of this repository
(`Spoke-Quaero-<version>-win-x64-net10.zip`, or the full zip if it cannot get .NET). The decisions behind it are in Roda's `docs/ROADMAP.md`, section 3az.

## Build and test

```powershell
git submodule update --init   # Roda-Look, the box Roda and its Spokes share
dotnet build Spoke-Quaero.slnx -p:Platform=x64
dotnet test  Spoke-Quaero.slnx -p:Platform=x64
```

You need Windows 10 or 11, 64-bit, and the .NET 10 SDK. DuckDB's native `duckdb.dll` alone is about 59 MB.

`pack.ps1` makes the two zips of a release: one with .NET in it, and a small one that runs on the .NET that Roda's Spokes share.

## Make a release

1. Set the version in `Directory.Build.props`.
2. Write the release notes in `docs/release-notes/<version>.md`.
3. Open a pull request. GitHub tests, packs and starts the program on Windows.
4. Merge it. GitHub does the same again and then publishes the release. If a test fails, it publishes nothing.

## The parts

| Part | How it works |
|---|---|
| Files | [DuckDB](https://duckdb.org) reads a CSV where it lies. It uses Latin-1 for the Windows code page, and its lenient mode when the strict reader refuses the file |
| Excel | `XlsxReader.cs` reads a workbook into memory, and opens the file with sharing |
| Grid | It fetches rows as you scroll and holds only the last pages. 2 million rows take about 300 MB in all, counted in under a second on the build PC |
| Sorting | It copies the result, sorted, into a new table. The grid's own column sorting is off, because it reads each row |
| Servers | All go through ODBC, so nothing of Microsoft, IBM, Oracle, Snowflake or Databricks ships with Quaero |
| Server rows | They are copied into DuckDB, so that the grid and the export work as for a CSV |
| Read-only check | `ReadOnlyGuard` in `ServerQuery.cs` looks at the words of the SQL and is not a parser. The real guard is a read-only login |
| SQL box | [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) (MIT). Completion never asks a server by itself |
| Progress | Each process that takes time shows a moving bar and the elapsed time in the status line |

## Sign-in

- Microsoft's ODBC driver does the Entra ID sign-in.
- For the Databricks CLI, Quaero runs `databricks auth token` for the host at each connection and gives the token to the driver.
- For the Snowflake CLI, Quaero reads the named connection in `connections.toml` at each connection.
- For a browser sign-in, Quaero asks the Databricks driver not to keep it. No setting to stop Snowflake's driver was found.

## The look

The window follows Roda's design rules: the font Jost, cut corners, raised buttons and thin double lines.

## Not tried

No real account was available on the build PC. These parts were not tried against a real service:

- Snowflake and Databricks, with each kind of sign-in;
- Microsoft Entra ID with Azure SQL;
- the columns of a real server in the list.

Not tried by hand: the colours of the SQL box, the completion list and the shade on brackets.
