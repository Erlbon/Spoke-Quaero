using System.Linq;
using Xunit;

namespace Quaero.Tests;

public sealed class SqlWordsTests
{
    [Fact]
    public void OffersListNamesBeforeWordsOnceEachAndOnlyThoseThatStartWithThePrefix()
    {
        var names = new[]
        {
            new SqlCompletion("sales_2026", "table"),
            new SqlCompletion("sales_2026_returns", "table"),
            new SqlCompletion("region", "column of sales_2026"),
            new SqlCompletion("region", "column of sales_regions"),
        };

        Assert.Equal(new[] { "sales_2026", "sales_2026_returns" }, SqlWords.Offers("SAL", names).Select(o => o.Text));
        Assert.Equal(new[] { "region", "regexp_matches", "regexp_replace" }, SqlWords.Offers("reg", names).Select(o => o.Text));
        Assert.Contains("select", SqlWords.Offers("sel", names).Select(o => o.Text));
        Assert.Equal("column of sales_2026", SqlWords.Offers("region", names).First().Kind);
    }

    [Fact]
    public void TheWordBeingTypedStartsAfterTheLastNonWordCharacter()
    {
        Assert.Equal(7, SqlWords.WordStart("select sal", 10));
        Assert.Equal(2, SqlWords.WordStart("a.b_1 ", 5));
    }

    [Fact]
    public void TheColourSchemeLoads()
    {
        var scheme = SqlWords.Highlighting();

        Assert.Equal("SQL", scheme.Name);
    }
}
