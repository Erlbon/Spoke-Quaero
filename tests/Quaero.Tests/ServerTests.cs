using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Quaero.Tests;

public sealed class ServerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quaero-tests-").FullName;
    private readonly string _target = "quaero-test-" + Guid.NewGuid().ToString("N");

    public void Dispose()
    {
        new ConnectionStore(Path.Combine(_dir, "connections.json")).Remove(_target);
        Directory.Delete(_dir, true);
    }

    [Theory]
    [InlineData("select * from orders", true)]
    [InlineData("  -- the big ones\n WITH x AS (select 1 a) select a from x;", true)]
    [InlineData("select 'delete; drop table t' as note, [update] from t", true)]
    [InlineData("select `a`, `it``s` from t", true)]
    [InlineData("select `it's` from t; drop table t", false)]
    [InlineData("delete from orders where id = 5", false)]
    [InlineData("select 1; drop table orders", false)]
    [InlineData("select * into copy from orders", false)]
    [InlineData("with x as (select 1 a) delete from t", false)]
    [InlineData("exec sp_who", false)]
    [InlineData("select 1 dbcc shrinkdatabase (sales)", false)]
    [InlineData("select 1 shutdown", false)]
    [InlineData("select [kill], 'restore' from t", true)]
    [InlineData("", false)]
    public void ReadOnlyGuardLetsOnlyASingleSelectThrough(string sql, bool allowed) =>
        Assert.Equal(allowed, ReadOnlyGuard.IsReadOnly(sql));

    [Fact]
    public void ThePasswordNeverReachesTheFileNotEvenFromAnOdbcConnectionText()
    {
        var path = Path.Combine(_dir, "connections.json");
        var store = new ConnectionStore(path);

        store.Save(new ServerConnection(_target, ServerKind.OdbcText, Text: "Driver={X};Server=s;Uid=me;Pwd=hunter2;Database=d"), null);

        Assert.DoesNotContain("hunter2", File.ReadAllText(path));
        Assert.Equal("hunter2", store.Password(_target));
        Assert.Equal("Driver={X};Server=s;Uid=me;Database=d", store.Load().Single().Text);
        Assert.Equal("Driver={X};Server=s;Uid=me;Database=d;Pwd={hunter2}", store.Load().Single().ConnectionString(store.Password(_target)));
    }

    [Theory]
    [InlineData("Driver={X};Server=s;Uid=me", "Driver={X};Server=s;Uid=me", "")]
    [InlineData("Driver={X};Token={a;b}}c};Server=s;", "Driver={X};Server=s", "Token={a;b}}c}")]
    [InlineData("Host=h; Auth_AccessToken = x ;Pwd=p;EnableTokenCache=0", "Host=h;EnableTokenCache=0", "Auth_AccessToken = x|Pwd=p")]
    [InlineData("Opt={a;Token=b};Server=s;Token=", "Opt={a;Token=b};Server=s;Token=", "")]
    public void TheSecretsOfAConnectionTextAreFoundByTheirName(string text, string rest, string secrets)
    {
        var split = TextSecrets.Split(text);

        Assert.Equal(rest, split.Text);
        Assert.Equal(secrets, string.Join("|", split.Secrets));
    }

    [Fact]
    public void ATokenInAnOdbcConnectionTextNeverReachesTheFileAndSurvivesAnEdit()
    {
        var path = Path.Combine(_dir, "connections.json");
        var store = new ConnectionStore(path);

        store.Save(new ServerConnection(_target, ServerKind.OdbcText, Text: "Driver={X};Token=t0k3n;Server=s;Pwd=hunter2"), null, isNew: true);
        store.Save(store.Load().Single() with { AllowChanges = true }, "");

        Assert.DoesNotContain("t0k3n", File.ReadAllText(path));
        Assert.DoesNotContain("hunter2", File.ReadAllText(path));
        Assert.Equal("Driver={X};Server=s;Token=t0k3n;Pwd=hunter2", store.Load().Single().ConnectionString(store.Password(_target)));

        store.Save(new ServerConnection(_target, ServerKind.SqlServer, "srv"), "");
        Assert.Null(store.Password(_target));
    }

    [Fact]
    public void ATokenThatAnOlderQuaeroKeptInTheFileMovesOutAndThePasswordStays()
    {
        var path = Path.Combine(_dir, "connections.json");
        var store = new ConnectionStore(path);
        store.Save(new ServerConnection(_target, ServerKind.OdbcText, Text: "Server=s"), "hunter2");
        File.WriteAllText(path, File.ReadAllText(path).Replace("Server=s", "Server=s;Token=t0k3n"));

        store.Save(store.Load().Single(), "");

        Assert.DoesNotContain("t0k3n", File.ReadAllText(path));
        Assert.Equal("Server=s;Token=t0k3n;Pwd={hunter2}", store.Load().Single().ConnectionString(store.Password(_target)));
    }

    [Fact]
    public void ADamagedConnectionsFileIsKeptAsideAndQuaeroStartsEmptyInsteadOfCrashing()
    {
        var path = Path.Combine(_dir, "connections.json");
        File.WriteAllText(path, "[ { \"Name\": \"prod\", \"Kind\": \"SqlSe");
        var store = new ConnectionStore(path);

        Assert.Empty(store.Load());
        Assert.Contains(".bad", store.TakeNotice());
        Assert.Null(store.TakeNotice());
        Assert.Equal("[ { \"Name\": \"prod\", \"Kind\": \"SqlSe", File.ReadAllText(path + ".bad"));

        store.Save(new ServerConnection(_target, ServerKind.SqlServer, "srv"), null);
        Assert.Equal(_target, store.Load().Single().Name);
        Assert.True(File.Exists(path + ".bad"));
    }

    [Fact]
    public void NamesAreQuotedTheWayTheServerReadsThem()
    {
        Assert.Equal("\"order\"", ServerConnection.QuoteName(null, "order"));
        Assert.Equal("\"a\"\"b\"", ServerConnection.QuoteName(new ServerConnection("s", ServerKind.Snowflake), "a\"b"));
        Assert.Equal("[a]]b]", ServerConnection.QuoteName(new ServerConnection("q", ServerKind.SqlServer), "a]b"));
        Assert.Equal("`a``b`", ServerConnection.QuoteName(new ServerConnection("d", ServerKind.Databricks), "a`b"));
        Assert.Equal("`order`", ServerConnection.QuoteName(new ServerConnection("m", ServerKind.OdbcDriver, Driver: "MySQL ODBC 8.0 Unicode Driver"), "order"));
        Assert.Equal("`order`", ServerConnection.QuoteName(new ServerConnection("t", ServerKind.OdbcText, Text: "Driver={MariaDB ODBC 3.1 Driver};Server=x"), "order"));
    }

    [Fact]
    public void ASavedPasswordSurvivesAnEditThatLeavesItBlank()
    {
        var store = new ConnectionStore(Path.Combine(_dir, "connections.json"));
        var connection = new ServerConnection(_target, ServerKind.SqlServer, "srv", "db", WindowsSignIn: false, User: "me");
        store.Save(connection, "s3cret");

        store.Save(connection with { Database = "other" }, "");

        Assert.Equal("s3cret", store.Password(_target));
        Assert.Equal("other", store.Load().Single().Database);
    }

    [Fact]
    public void ANewConnectionNeverReplacesAnotherOneOrTakesItsPassword()
    {
        var path = Path.Combine(_dir, "connections.json");
        var store = new ConnectionStore(path);
        store.Save(new ServerConnection(_target, ServerKind.SqlServer, "old", WindowsSignIn: false, User: "me"), "s3cret", isNew: true);
        var other = new ServerConnection(_target.ToUpperInvariant(), ServerKind.SqlServer, "new", WindowsSignIn: false, User: "me");

        Assert.Throws<InvalidOperationException>(() => store.Save(other, "", isNew: true));
        Assert.Equal("old", store.Load().Single().Server);
        Assert.Equal("s3cret", store.Password(_target));

        // the list was lost (a damaged file is set aside), but the old password is still in the Credential Manager
        File.Delete(path);
        store.Save(other, "", isNew: true);
        Assert.Null(store.Password(_target));
    }

    [Fact]
    public void SqlServerUsesTheNewestMicrosoftOdbcDriverAndSetsReadOnlyIntentUnlessChangesAreAllowed()
    {
        var driver = ServerConnection.SqlServerDriver(new[] { "SQL Server", "ODBC Driver 17 for SQL Server", "ODBC Driver 18 for SQL Server", "Other ODBC Driver 19 for SQL Server" });
        var connection = new ServerConnection("n", ServerKind.SqlServer, "srv", "db", TrustCertificate: true);

        Assert.Equal("ODBC Driver 18 for SQL Server", driver);
        Assert.Contains("Server={srv};Database={db};Trusted_Connection=yes;TrustServerCertificate=yes;ApplicationIntent=ReadOnly;", connection.ConnectionString(null));
        Assert.DoesNotContain("ApplicationIntent", (connection with { AllowChanges = true }).ConnectionString(null));
    }

    [Fact]
    public void SnowflakeAndDatabricksBuildTheirOdbcTextFromTheFormsFieldsAndABrowserSignInNeedsNoPassword()
    {
        var snowflake = new ServerConnection("s", ServerKind.Snowflake, "org-acct", "SALES", User: "me", Warehouse: "WH", Role: "ANALYST");
        var databricks = new ServerConnection("d", ServerKind.Databricks, "adb-1.azuredatabricks.net", "main", HttpPath: "/sql/1.0/warehouses/abc", Schema: "default");

        Assert.Contains("Server={org-acct.snowflakecomputing.com};Uid={me};Pwd={pw};Database={SALES};Warehouse={WH};Role={ANALYST};", snowflake.ConnectionString("pw"));
        Assert.Contains("Authenticator=externalbrowser;", (snowflake with { BrowserSignIn = true }).ConnectionString(null));
        Assert.DoesNotContain("Pwd=", (snowflake with { BrowserSignIn = true }).ConnectionString(null));
        Assert.Contains("Host={adb-1.azuredatabricks.net};Port=443;HTTPPath={/sql/1.0/warehouses/abc};SSL=1;ThriftTransport=2;AuthMech=3;Uid=token;Pwd={tok};Catalog={main};Schema={default};", databricks.ConnectionString("tok"));
        Assert.Contains("AuthMech=11;Auth_Flow=0;Auth_AccessToken={cli-token};", (databricks with { CliSignIn = true }).ConnectionString("cli-token"));
        Assert.Contains("AuthMech=11;Auth_Flow=2;EnableTokenCache=0;", (databricks with { BrowserSignIn = true }).ConnectionString(null));
    }

    [Fact]
    public void SqlServerCanSignInWithMicrosoftEntraIdInTheBrowserWithoutAPassword()
    {
        var azure = new ServerConnection("n", ServerKind.SqlServer, "x.database.windows.net", "db", WindowsSignIn: false, User: "me@firm.no", BrowserSignIn: true);

        var text = azure.ConnectionString(null);

        Assert.Contains("Authentication=ActiveDirectoryInteractive;Uid={me@firm.no};", text);
        Assert.DoesNotContain("Pwd=", text);
        Assert.DoesNotContain("Trusted_Connection", text);
    }

    [Fact]
    public void ADatabricksAccessTokenNeverReachesTheFile()
    {
        var path = Path.Combine(_dir, "connections.json");
        var store = new ConnectionStore(path);

        store.Save(new ServerConnection(_target, ServerKind.Databricks, "host", HttpPath: "/p"), "dapi-secret-token");

        Assert.DoesNotContain("dapi-secret-token", File.ReadAllText(path));
        Assert.Equal("dapi-secret-token", store.Password(_target));
        Assert.Equal(ServerKind.Databricks, store.Load().Single().Kind);
    }

    [Fact]
    public void AMissingSnowflakeDriverIsNamedWithTheMakersDownloadPage()
    {
        if (ServerConnection.MakerDriverInstalled(ServerKind.Snowflake)) return;
        var error = Assert.Throws<InvalidOperationException>(() => new ServerConnection("n", ServerKind.Snowflake, "acct", User: "me").Open("pw"));

        Assert.Contains("Snowflake ODBC", error.Message);
        Assert.Contains("docs.snowflake.com", error.Message);
    }

    [Fact]
    public void AMissingOdbcDriverIsNamedNotLeftToTheDriversOwnError()
    {
        var connection = new ServerConnection("n", ServerKind.OdbcDriver, "srv", Driver: "NetezzaSQL No Such Driver");

        var error = Assert.Throws<InvalidOperationException>(() => connection.Open(null));

        Assert.Contains("NetezzaSQL No Such Driver", error.Message);
    }
}
