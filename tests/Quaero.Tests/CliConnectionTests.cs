using System;
using System.IO;
using Xunit;

namespace Quaero.Tests;

public sealed class CliConnectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("quaero-tests-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string FakeCli(string body)
    {
        var path = Path.Combine(_dir, "databricks.cmd");
        File.WriteAllText(path, "@echo off\r\n" + body + "\r\n");
        return path;
    }

    [Fact]
    public void TheTokenIsReadFromTheClisJsonAndTheHostGetsItsScheme()
    {
        var cli = FakeCli("echo {\"access_token\":\"dapi-from-cli\",\"token_type\":\"Bearer\",\"expiry\":\"2026-12-17T12:00:00Z\"}\r\necho %2 %3>\"" + Path.Combine(_dir, "args.txt") + "\"");

        var token = DatabricksCli.Token("adb-1.azuredatabricks.net", cli);

        Assert.Equal("dapi-from-cli", token);
        Assert.Equal("token https://adb-1.azuredatabricks.net", File.ReadAllText(Path.Combine(_dir, "args.txt")).Trim().Replace("\"", ""));
    }

    [Fact]
    public void ANotSignedInCliGivesAnErrorThatSaysHowToSignIn()
    {
        var cli = FakeCli("echo cache: no token for host 1>&2\r\nexit /b 1");

        var error = Assert.Throws<InvalidOperationException>(() => DatabricksCli.Token("adb-1.azuredatabricks.net", cli));

        Assert.Contains("no token for host", error.Message);
        Assert.Contains("databricks auth login --host https://adb-1.azuredatabricks.net", error.Message);
    }

    [Fact]
    public void ASnowflakeCliConnectionIsReadFromItsFileAndBuiltIntoTheConnectionText()
    {
        var home = Environment.GetEnvironmentVariable("SNOWFLAKE_HOME");
        File.WriteAllText(Path.Combine(_dir, "connections.toml"),
            "# mine\r\n[default]\r\naccount = 'x'\r\n\r\n[prod]\r\naccount = 'org-acct'\r\nuser = \"ann\"\r\npassword = 'pa}ss'\r\nwarehouse = 'WH'\r\nrole = 'R'\r\n\r\n"
            + "[jwt]\r\naccount = 'org-acct2'\r\nuser = 'bob'\r\nauthenticator = 'SNOWFLAKE_JWT'\r\nprivate_key_file = '" + Path.Combine(_dir, "k.p8") + "'\r\n\r\n"
            + "[oauth]\r\naccount = 'org-acct3'\r\nauthenticator = 'oauth'\r\ntoken_file_path = '" + Path.Combine(_dir, "t.txt") + "'\r\n");
        File.WriteAllText(Path.Combine(_dir, "t.txt"), "tok123\r\n");
        Environment.SetEnvironmentVariable("SNOWFLAKE_HOME", _dir);
        try
        {
            Assert.Equal(new[] { "default", "prod", "jwt", "oauth" }, SnowflakeCli.Names());
            var connection = (string name) => new ServerConnection(name, ServerKind.Snowflake, name, "", CliSignIn: true).ConnectionString(null);

            var prod = connection("prod");
            Assert.Contains("Server={org-acct.snowflakecomputing.com};Uid={ann};Pwd={pa}}ss};", prod);
            Assert.Contains("Warehouse={WH};Role={R};", prod);
            Assert.Contains("Authenticator={SNOWFLAKE_JWT};PRIV_KEY_FILE={" + Path.Combine(_dir, "k.p8") + "};", connection("jwt"));
            Assert.Contains("Authenticator={oauth};Token={tok123};", connection("oauth"));
            Assert.Contains("is not in", Assert.Throws<InvalidOperationException>(() => connection("nope")).Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SNOWFLAKE_HOME", home);
        }
    }

    [Fact]
    public void ATableHeaderWithATrailingCommentStillStartsItsOwnTable()
    {
        var all = SnowflakeCli.Parse("[dev]\naccount = 'dev-acct'\n[prod] # live\naccount = 'prod-acct'\n[\"other\"]  # more\naccount = 'o'\n");

        Assert.Equal(new[] { "dev", "prod", "other" }, all.Keys);
        Assert.Equal("dev-acct", all["dev"]["account"]);
        Assert.Equal("prod-acct", all["prod"]["account"]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"token_type\":\"Bearer\"}")]
    [InlineData("{\"access_token\":\"\"}")]
    public void OutputWithoutATokenIsRefusedNotUsed(string output) =>
        Assert.Contains("not with a token", Assert.Throws<InvalidOperationException>(() => DatabricksCli.Parse(output)).Message);
}
