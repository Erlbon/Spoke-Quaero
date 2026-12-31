# Files, queries and results

Back to the [README](../README.md).

## Open a file

Press **Open...**, drop files on the window, or give them on the command line: `Quaero.exe file.csv sales.xlsx`.

Each file becomes a table with a short name, made from the file name. The list on the left shows the tables. Open a table
in the list to see its columns and their types. Double-click a name to put it in the SQL.

### CSV files

- Quaero reads the file where it is and does not change it.
- You can also write the path of a file in the SQL, between quotes.
- A file in the Windows code page, for example Excel's "CSV (semicolon delimited)", is read as Latin-1.
- If a file has small errors, such as mixed line endings, Quaero reads it in a less strict mode.

### Excel files

- Quaero reads `.xlsx` and `.xlsm`. For an old `.xls` file, save it as `.xlsx` in Excel first.
- Each visible sheet becomes a table. Sheet `Q1` of `Sales.xlsx` is the table `Sales_Q1`.
- The header is the first row with as many filled cells as the widest row. Quaero skips a title above it.
- The value of a merged cell fills all the cells of the merged area, below the header.
- A column of only numbers, dates or yes/no values keeps that type. A column with different kinds is text.
- A formula gives the value that Excel saved last.
- The file can stay open in Excel.
- Quaero reads the whole workbook into memory. If it is too big, Quaero refuses it. Save the sheet as CSV instead.

## Write and run SQL

Choose where the SQL runs in the list after the word "on". Choose **Files and kept results** for your files, or choose a
server. For a server, first read [Work with a server](SERVERS.md).

Press **Run (F5)**. If you selected a part of the SQL, only that part runs. **Cancel** stops a long run.

For files, use the SQL of [DuckDB](https://duckdb.org). A statement that returns no rows, such as `create view`, says Done.

> [!WARNING]
> Check the file name before you run `copy ... to 'file'` on your files. DuckDB then writes over a file with that name.
> Quaero does not ask first, and the old file does not go to the Recycle Bin. Copy the old file first if you need it.

The box helps you while you type:

- It shows line numbers and colours: keywords blue, strings green, numbers brown, comments grey.
- After 3 letters, or at **Ctrl+Space**, it offers names and SQL words. Press **Enter** or **Tab** to take one.
- It offers names from a server only after you opened them in the list on the left.
- When the cursor is next to a bracket, that bracket and its partner get a shade. Brackets in strings and comments count too.

## The grid

The line at the bottom shows how many rows there are. You can scroll to each of them. Numbers and dates look as they do in
the language of your Windows.

Click a column header to sort all the rows. Click again to turn the order around. Empty values come last. **Keep as
table...** and **Export...** use the order that you see.

Sorting needs memory. When the PC has less than 1 GB of free memory, Quaero refuses. Write `order by` in the SQL instead.

## Save a result

| Button | What it makes |
|---|---|
| **Export...** | A CSV or Excel file with all the rows. Windows asks before it replaces a file |
| **Save for an AI tool...** | A new CSV or Parquet file in a folder that you choose. Its path goes to the clipboard |
| **Keep as table...** | A table in Quaero, to use in the next query together with your files |

- For a CSV, choose the separator beside **Export...**. A file with commas always has a decimal point.
- If you do not choose, the separator and the decimal sign are those of the CSV that you asked about, or those of Windows.
- An Excel file can have 1,048,575 rows. Quaero refuses a longer result and tells you why.
- A CSV for an AI tool always has commas and a decimal point.

> [!WARNING]
> Save each result that you need before you close Quaero. Results and tables from **Keep as table...** are only in memory.
> You cannot get them back, but you can run the SQL again.

> [!WARNING]
> Look at the rows before you give a file to an AI tool. The file has all the rows of the result, also private ones. After you
> send it, you cannot take it back. Quaero itself sends it to no one.

## Tabs and SQL files

Each tab has its own SQL, its own place to run and its own result. When you start Quaero again, the tabs and their SQL come
back. The results do not.

**Open...** also takes `.sql` files. A dot before the name shows that you changed the SQL. **Save SQL...** writes the tab to
its file, and asks for a name the first time.

If you close a tab with SQL that is not saved, Quaero asks if you want to save it. If you answer **No**, the SQL is gone.
If you ran it before, you can find it in **History...**.

> [!WARNING]
> To keep the old version of a `.sql` file, copy it first. **Save SQL...** writes over the file of the tab without a question,
> and the old text does not go to the Recycle Bin.

## History

**History...** shows the last 500 runs, with the newest first. You see the time, the place, the number of rows and how long it
took, or the error. **Use** puts the SQL back in the box.

> [!WARNING]
> Do not write a password in your SQL. The history keeps the text exactly as you wrote it, in a file that is not encrypted.
> If it occurs, press **Clear history** and close the tab.

> [!WARNING]
> Save the SQL that you still need before you press **Clear history**. It removes the SQL of all the runs, and you cannot get
> it back. Your open tabs and `.sql` files stay.

## Where Quaero keeps your work

The folder is `Home\<your user name>\Quaero` in the Roda folder (usually `C:\Roda`). Without Roda on the PC, it is
`%APPDATA%\Spoke-Quaero`. Quaero moves the files from there when it finds Roda. Quaero sends these files to no one.

| File | What is in it |
|---|---|
| `tabs.json` | The open tabs and their SQL |
| `history.json` | The last 500 runs, with their SQL |
| `connections.json` | Your servers, without the passwords. See [Work with a server](SERVERS.md#where-your-passwords-are) |
