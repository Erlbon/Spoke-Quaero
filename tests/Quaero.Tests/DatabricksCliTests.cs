using System;
using System.IO;
using Xunit;

namespace Quaero.Tests;

public sealed class DatabricksCliTests : IDisposable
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

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"token_type\":\"Bearer\"}")]
    [InlineData("{\"access_token\":\"\"}")]
    public void OutputWithoutATokenIsRefusedNotUsed(string output) =>
        Assert.Contains("not with a token", Assert.Throws<InvalidOperationException>(() => DatabricksCli.Parse(output)).Message);
}
