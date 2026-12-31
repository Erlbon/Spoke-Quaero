# Work with a server

Back to the [README](../README.md).

Quaero can run SQL on a database server and show the rows in the same grid. It uses an ODBC driver from the maker of the
database.

## Install the driver

The driver must be 64-bit. If it is missing, Quaero tells you its name.

| Database | Driver |
|---|---|
| SQL Server, Azure SQL | Microsoft's ODBC Driver 18 for SQL Server, or 17 |
| Snowflake | [Snowflake ODBC](https://docs.snowflake.com/en/developer-guide/odbc/odbc-download) 4 |
| Databricks | [Databricks ODBC](https://docs.databricks.com/aws/en/integrations/odbc/download) |
| Netezza, Oracle and others | The ODBC driver from the maker, for example IBM or Oracle |

For Snowflake and Databricks, **Get the driver...** in the connection window opens the download page.

## Make a connection

1. Press **New connection...**.
2. Type a name for the connection that you do not use yet.
3. Choose the kind of server and fill in the boxes.
4. Leave **Allow changes** off.
5. Press **Test**.
6. Press **Save**.

Each connection needs a name of its own. To change a connection, right-click it and choose **Edit...**.

| Kind | What you fill in | How you can sign in |
|---|---|---|
| SQL Server | The server and the database | Your Windows account, a user name and password, or Microsoft Entra ID in the browser |
| Snowflake | The account. You can add a database, schema, warehouse and role | A user name and password, your browser, or a connection of the Snowflake CLI |
| Databricks | The host and the HTTP path. You can add a catalog and schema | An access token, your browser, or the sign-in of the Databricks CLI |
| ODBC driver | The driver, the server and the database | Your Windows account, or a user name and password |
| ODBC connection text | The whole text | As the text says |

> [!WARNING]
> Tick **Trust the server's certificate** only for a server on a network that you trust. Quaero then does not check which
> server answers, so another computer can pretend to be it and get your password. To go back, remove the tick.

### Sign in with a command-line tool

- **Databricks CLI:** first type `databricks auth login` in a terminal. Quaero asks the tool for a token at each connection.
- **Snowflake CLI:** give the name of a connection from its file `connections.toml`. Quaero reads the file at each connection.

Quaero keeps no copy of these tokens and passwords. You install the tools yourself:
[Databricks CLI](https://docs.databricks.com/aws/en/dev-tools/cli/install),
[Snowflake CLI](https://github.com/snowflakedb/snowflake-cli/releases). Two more tools go with these services, but Quaero does
not use them: [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) and
[SnowSQL](https://docs.snowflake.com/en/user-guide/snowsql-install-config).

## Run a query

1. Open the server in the list on the left to see its tables, views and columns.
2. Choose the server in the list after the word "on".
3. Type the SQL in the language of that server.
4. Press **Run (F5)**.

Quaero copies all the rows of the answer to your PC. The line at the bottom counts them. When the PC has less than 1 GB of
free memory, Quaero stops and keeps nothing. Ask for fewer rows, for example with `where`.

**Cancel** stops the run. Quaero sets no time limit.

## Queries that change data

A new connection is read-only: Quaero runs only one `select` or `with` query. It refuses `insert`, `update`, `delete`, `drop`
and other words that change data.

> [!WARNING]
> Do not trust this check alone. Quaero looks at the words of the SQL, and some commands and functions that change data can
> pass. Ask the administrator of the database for a sign-in that can only read. Quaero cannot undo a change.

To change data, right-click the server, choose **Edit...** and tick **Allow changes**.

> [!WARNING]
> Make a backup of the data before you run SQL that changes or deletes it. With **Allow changes**, Quaero:
>
> - runs the SQL at once and does not ask;
> - starts no transaction, so the server usually keeps each change at once;
> - has no undo. **Cancel** does not take back what is done;
> - runs only the part that you selected. An `update` or `delete` without its `where` line changes all the rows.
>
> Only the administrator of the database can bring the data back, and only from a backup.

To work more safely:

1. Run a `select` with the same `where` first, and look at the rows.
2. Select no part of the SQL, or make sure that you selected all of it.
3. Run one statement at a time. If you run more, Quaero shows only the first answer. If a later statement fails, Quaero shows its
   error and no rows, but the statements before it can be done already.
4. If your server has transactions, write the start and the end in the same run. Quaero closes the connection after each run.
5. Remove the tick at **Allow changes** when you are ready.

## Where your passwords are

- Passwords and tokens are in the Credential Manager of Windows, under the name `Spoke-Quaero/<connection>`.
- The other settings are in `connections.json` in [Quaero's folder](FILES-AND-RESULTS.md#where-quaero-keeps-your-work). This file is not encrypted.
- In an ODBC connection text, Quaero moves the secrets to the Credential Manager. These are the settings with a name that ends in
  `Pwd`, `Password`, `Passphrase`, `Passcode`, `Secret`, `Token` or `ApiKey`. To change one, type all the secrets of that text again.

> [!WARNING]
> A secret under another name stays in `connections.json` as you typed it. Quaero 0.1.6 and older kept a token there too. To
> move that token, right-click the server, choose **Edit...** and save. Then make a new token at the server, because the old one
> was in a file that is not encrypted.

Quaero does not remember a sign-in in the browser. It also asks the Databricks driver not to keep one. The Snowflake driver
can keep its own sign-in.

The history keeps the SQL that you run on a server. See [History](FILES-AND-RESULTS.md#history).

## Remove a connection

> [!WARNING]
> Write down the settings that you need before you choose **Remove**. The connection and its password go away from this PC, and
> you cannot get them back. The database does not change.

Right-click the server and choose **Remove**.

If Quaero cannot read `connections.json`, it keeps the damaged file with the ending `.bad` and starts with no servers.
