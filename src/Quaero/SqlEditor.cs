using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace Quaero;

/// <summary>
/// 3371B: the words the SQL box colours and completes. One list feeds both, so a word is coloured because it is offered.
/// AvalonEdit's own colour schemes include none for SQL, so the scheme is written here, in the colours of the mockup
/// Erlend chose from (blue keywords, green strings, brown numbers, grey comments).
/// </summary>
public static class SqlWords
{
    public static readonly string[] Keywords =
    {
        "select", "from", "where", "group", "by", "order", "having", "limit", "offset", "distinct", "as", "and", "or", "not",
        "in", "is", "null", "like", "ilike", "between", "exists", "case", "when", "then", "else", "end", "join", "inner",
        "left", "right", "full", "outer", "cross", "on", "using", "union", "all", "intersect", "except", "with", "recursive",
        "insert", "into", "values", "update", "set", "delete", "create", "table", "view", "temp", "temporary", "drop", "alter",
        "replace", "if", "asc", "desc", "nulls", "first", "last", "over", "partition", "window", "pivot", "unpivot", "qualify",
        "sample", "describe", "show", "explain", "copy", "to", "attach", "detach", "pragma", "true", "false", "interval",
    };

    public static readonly string[] Functions =
    {
        "count", "sum", "avg", "min", "max", "round", "coalesce", "nullif", "lower", "upper", "trim", "length", "substring",
        "concat", "cast", "try_cast", "strftime", "date_trunc", "year", "month", "day", "read_csv", "read_parquet", "range",
        "generate_series", "row_number", "rank", "dense_rank", "lag", "lead", "string_agg", "any_value", "list", "unnest",
        "regexp_matches", "regexp_replace", "split_part", "abs", "floor", "ceil", "now", "current_date",
    };

    /// <summary>The scheme as AvalonEdit's XSHD, with the keyword list filled in.</summary>
    public static string HighlightingXml()
    {
        var words = new StringBuilder();
        foreach (var word in Keywords) words.Append("<Word>").Append(word).Append("</Word>");
        return $"""
            <SyntaxDefinition name="SQL" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
              <Color name="Comment" foreground="#5F5E5A" fontStyle="italic" />
              <Color name="String" foreground="#3B6D11" />
              <Color name="Number" foreground="#854F0B" />
              <Color name="Keyword" foreground="#185FA5" fontWeight="bold" />
              <RuleSet ignoreCase="true">
                <Span color="Comment" begin="--" />
                <Span color="Comment" multiline="true" begin="/\*" end="\*/" />
                <Span color="String" multiline="true" begin="'" end="'" />
                <Span begin="&quot;" end="&quot;" />
                <Keywords color="Keyword">{words}</Keywords>
                <Rule color="Number">\b\d+(\.\d+)?\b</Rule>
              </RuleSet>
            </SyntaxDefinition>
            """;
    }

    public static IHighlightingDefinition Highlighting()
    {
        using var reader = XmlReader.Create(new StringReader(HighlightingXml()));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    /// <summary>The start of the word that ends at <paramref name="caret"/>: letters, digits and underscores.</summary>
    public static int WordStart(string text, int caret)
    {
        var start = caret;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
        return start;
    }

    /// <summary>
    /// What the box offers for a prefix: the names of the opened files, sheets, kept results and the server tables already
    /// opened in the tree, their columns, then the SQL words. Each name once, those that start with the prefix only.
    /// </summary>
    public static List<SqlCompletion> Offers(string prefix, IEnumerable<SqlCompletion> names)
    {
        var words = Keywords.Concat(Functions).Select(w => new SqlCompletion(w, ""));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return names.Concat(words)
            .Where(o => o.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && seen.Add(o.Text))
            .ToList();
    }
}

/// <summary>One entry of the completion list; Insert differs from Text when a name needs quoting.</summary>
public sealed class SqlCompletion : ICompletionData
{
    private readonly string _insert;

    public SqlCompletion(string text, string kind, string? insert = null)
    {
        Text = text;
        Kind = kind;
        _insert = insert ?? text;
    }

    public string Kind { get; }

    public System.Windows.Media.ImageSource? Image => null;

    public string Text { get; }

    public object Content => Kind.Length == 0 ? Text : $"{Text}    {Kind}";

    public object Description => Kind.Length == 0 ? Text : $"{Text}: {Kind}";

    public double Priority => 0;

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
        textArea.Document.Replace(completionSegment, _insert);
}
