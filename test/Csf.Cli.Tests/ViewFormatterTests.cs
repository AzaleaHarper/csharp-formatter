using System.Diagnostics.CodeAnalysis;
using Csf.Domain;
using Csf.Razor;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// What csf does with a view it cannot lay out in full (spec § 13): the smallest construct
/// stays as it is written, and only then the one around it.
/// </summary>
public sealed class ViewFormatterTests
{
    private const string View
        = "<div>\n<b>1</b>   <i>2</i>\n@if (Model.A) { <u>3</u> }\n</div>\n";

    [Fact]
    public void AConstructWhoseCSharpHasNoLayoutStaysAsWritten()
    {
        var formatted
            = Format(
                View,
                static pieces => new Broken(
                    pieces,
                    brokenIn: "Model.A"));

        Assert.Equal(
            "<div>\n  <b>1</b>\n  <i>2</i>\n\n  @if (Model.A) { <u>3</u> }\n</div>\n",
            formatted.Text);

        Assert.False(
            Assert.Single(formatted.Kept)
                .ByCheck);
    }

    [Fact]
    public void AConstructWhoseLayoutChangesThePageStaysAsWritten()
    {
        var formatted
            = Format(
                View,
                static pieces => new Broken(
                    pieces,
                    becomes: "Model.A + 1",
                    brokenIn: "Model.A"));

        Assert.Equal(
            "<div>\n  <b>1</b>\n  <i>2</i>\n\n  @if (Model.A) { <u>3</u> }\n</div>\n",
            formatted.Text);

        Assert.True(
            Assert.Single(formatted.Kept)
                .ByCheck);
    }

    [Fact]
    public void AConstructWhoseLayoutDoesNotParseStaysAsWritten()
    {
        var formatted
            = Format(
                View,
                static pieces => new Broken(
                    pieces,
                    becomes: "Model.A)) { \"",
                    brokenIn: "Model.A"));

        Assert.Equal(
            "<div>\n  <b>1</b>\n  <i>2</i>\n\n  @if (Model.A) { <u>3</u> }\n</div>\n",
            formatted.Text);

        Assert.True(
            Assert.Single(formatted.Kept)
                .ByCheck);
    }

    // Each of these lines once took a try of its own, and a view had two hundred.
    [Fact]
    public void ALongPageOfOneShapeIsAllLaidOut()
        => Assert.Equal(
            string.Concat(
                Enumerable.Repeat(
                    "<br/>\n@Model.Name\n",
                    500)),
            Format(
                string.Concat(
                    Enumerable.Repeat(
                        "<br /> @Model.Name\n",
                        500)))
                .Text);

    // The parser copied all elements in front of each: minutes.
    [Fact]
    public async Task ALongParagraphTakesNoLongTime()
    {
        var formatted
            = await Task.Run(
                () => Format(
                    $"<p>{string.Concat(
                        Enumerable.Repeat(
                            "<b>1</b> @a ",
                            40_000))}</p>"))
                .WaitAsync(
                    TimeSpan.FromSeconds(60));

        Assert.NotNull(formatted.Text);

        Assert.Empty(formatted.Kept);
    }

    // The view says itself that it is none, whatever tags are in it.
    [Theory]
    [InlineData("Response.ContentType = \"text/plain\";")]
    [InlineData("Context.Response.ContentType = \"text/css; charset=utf-8\";")]
    [InlineData(
        """ViewContext.HttpContext.Response.ContentType ??= a ? "text/html" : "application/json";""")]
    [InlineData("Response.ContentType = $\"text/calendar; method={a}\";")]
    [InlineData("Response.Headers.ContentType = \"text/csv\";")]
    [InlineData("Response.Headers[\"content-type\"] = \"text/csv\";")]
    [InlineData("Response.Headers[HeaderNames.ContentType] = \"text/csv\";")]
    [InlineData(
        "Context.Response.Headers.Append(\"Content-Type\", \"text/javascript\");")]
    [InlineData("Response.AddHeader(\"Content-Type\", \"text/csv\");")]
    [InlineData(
        "Response.ContentType = System.Net.Mime.MediaTypeNames.Text.Plain;")]
    [InlineData("var b = Context.Response; b.ContentType = \"text/csv\";")]
    [InlineData("if (a) { Response.ContentType = \"text/csv\"; }")]
    public void APageOfAnotherTypeKeepsItsLines(
        string code)
        => Assert.EndsWith(
            "}\n1   2\n   <p class=\"a\">3   4</p>\n",
            Format(
                $"@{{ {code} }}\n1   2\n   <p class=\"a\">3   4</p>\n").Text);

    [Theory]
    [InlineData("Response.ContentType = \"text/html; charset=utf-8\";")]
    [InlineData("Response.ContentType = \"text/vnd.turbo-stream.html\";")]
    [InlineData(
        "Response.ContentType = System.Net.Mime.MediaTypeNames.Text.Html;")]
    [InlineData("/* Response.ContentType = \"text/plain\"; */")]
    [InlineData("var b = new Attachment { ContentType = \"image/png\" };")]
    [InlineData("if (Response.ContentType == \"text/plain\") { }")]
    [InlineData("Response.ContentType = a;")]
    public void APageOfHtmlIsLaidOut(
        string code)
        => Assert.EndsWith(
            "}\n1 2\n<p class=\"a\">3 4</p>\n",
            Format(
                $"@{{ {code} }}\n1   2\n   <p class=\"a\">3   4</p>\n").Text);

    // No tag, no HTML: the text of a mail or a robots.txt, where each line break counts.
    [Theory]
    [InlineData(
        "A: *\n\n\nB:  @Model.C\n   D\n",
        "A: *\n\n\nB:  @Model.C\n   D\n")]
    [InlineData(
        "1 2\n3   4",
        "1 2\n3   4")]
    [InlineData(
        "A\n@if (a) { <text>B  C\n</text> }\nD\n\n\n",
        "A\n@if (a)\n{\n  <text>B  C\n</text>\n}\nD\n\n\n")]
    [InlineData(
        "a <5\n  b\n",
        "a <5\n  b\n")]
    [InlineData(
        "A\n   <b>1</b>\n",
        "A <b>1</b>\n")]
    [InlineData(
        "A: @B.C( 1,2 )\n\n\n@B.C( 1,2 )\n",
        "A: @B.C(1, 2)\n\n\n@B.C(\n  1,\n  2)\n")]
    // `<` and a letter are no tag of HTML yet.
    [InlineData(
        "Hello,\n\nSee <https://a.b/c>\n  or <name@@host.c>.\n",
        "Hello,\n\nSee <https://a.b/c>\n  or <name@@host.c>.\n")]
    [InlineData(
        "a List<string>  b\n  c\n@B.C( 1,2 )\n",
        "a List<string>  b\n  c\n@B.C(\n  1,\n  2)\n")]
    [InlineData(
        "Fill in <title>  <your name>\n b\n",
        "Fill in <title>  <your name>\n b\n")]
    [InlineData(
        "Run it with <input>\n  or  <table>.\n",
        "Run it with <input>\n  or  <table>.\n")]
    [InlineData(
        "/// <param name=\"a\">1</param>\n   b\n",
        "/// <param name=\"a\">1</param>\n   b\n")]
    // XML, whose whitespace is content and whose names are its own.
    [InlineData(
        "<?xml version=\"1.0\"?>\n<rss><channel>\n<link>http://a.b</link><title> 1 </title>\n   @if (a) { <text><p>2</p></text> }\n</channel></rss>\n",
        "<?xml version=\"1.0\"?>\n<rss><channel>\n<link>http://a.b</link><title> 1 </title>\n    @if (a)\n    {\n      <text><p>2</p></text>\n    }\n</channel></rss>\n")]
    [InlineData(
        "<feed xmlns=\"http://www.w3.org/2005/Atom\"><title>1</title><p>2</p></feed>\n",
        "<feed xmlns=\"http://www.w3.org/2005/Atom\"><title>1</title><p>2</p></feed>\n")]
    [InlineData(
        "<p>1</p><link>http://a.b</link>\n",
        "<p>1</p><link>http://a.b</link>\n")]
    public void APageThatIsNoHtmlKeepsItsLines(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view).Text);

    // They are members of the page's class: a type among them is nested.
    [Fact]
    public void ATypeInFunctionsIsPrivate()
        => Assert.Equal(
            "@functions\n{\n  private class A { }\n}\n<b>1</b>",
            ViewFormatter.Format(
                "@functions {\n  class A { }\n}\n<b>1</b>",
                new ViewOptions(),
                static valueNames => new ViewPieces(
                    CsfOptions.Default,
                    valueNames))
                .Text);

    // A name the view itself gives to markup may write a quote; that of an attribute is none.
    [Theory]
    [InlineData(
        "<p class=\"a\">1</p>@{ var b = Html.Raw(c); }\n<input value=@b />",
        "<input value=@b />")]
    [InlineData(
        "<p title=\"a\">1</p>@Html.Raw(c)\n<input value=@title />",
        "<input value=\"@title\"/>")]
    public void AValueOfMarkupGetsNoQuotes(
        string view,
        string expected)
        => Assert.EndsWith(
            $"\n{expected}\n",
            Format($"{view}\n").Text);

    [Theory]
    [InlineData(
        "<b>@if (a) {</b>",
        1)]
    [InlineData(
        "<b>1</b>\n@{ var a = \"; }\n",
        2)]
    [InlineData(
        "<b>1</b>\n\n@section A {\n",
        3)]
    public void AViewRazorCannotReadIsAnError(
        string view,
        int line)
    {
        var formatted
            = Format(view);

        Assert.Null(formatted.Text);

        Assert.True(formatted.IsError);

        Assert.Equal(
            line,
            formatted.Line);

        Assert.StartsWith(
            "parse error: RZ",
            formatted.Message,
            StringComparison.Ordinal);
    }

    // Its message names the line, whatever the reason.
    [Fact]
    public void AViewWithANameOfCsfsOwnIsLeftWithItsLine()
    {
        var formatted
            = Format("<p>1</p>\n\n@__csf_a\n");

        Assert.Null(formatted.Text);

        Assert.False(formatted.IsError);

        Assert.Equal(
            3,
            formatted.Line);
    }

    // C# that Razor takes and the C# parser does not: the page around it is laid out.
    [Fact]
    public void CSharpThatDoesNotParseStaysAsWritten()
    {
        var formatted
            = Format("<div>\n<b>1</b>   <i>2</i>\n@{ a b c; }\n</div>\n");

        Assert.Equal(
            "<div>\n  <b>1</b>\n  <i>2</i>\n\n  @{ a b c; }\n</div>\n",
            formatted.Text);
    }

    // Far more levels than anyone writes, in a time that does not double with each.
    [Theory]
    [InlineData(
        60,
        "<div>\n<p>2</p>\n@* a *@\n",
        "</div>\n")]
    [InlineData(
        3000,
        "<div>",
        "</div>")]
    public async Task DeepNestingTakesNoLongTime(
        int levels,
        string start,
        string end)
    {
        var view
            = string.Concat(
                Enumerable.Repeat(
                    start,
                    levels))
            + "1"
            + string.Concat(
                Enumerable.Repeat(
                    end,
                    levels));

        var formatted
            = await Task.Run(
                () => Format(view))
                .WaitAsync(
                    TimeSpan.FromSeconds(60));

        Assert.NotNull(formatted.Text);

        Assert.Empty(formatted.Kept);
    }

    [Theory]
    // Whitespace in front of an expression is output.
    [InlineData(
        "<b>1</b>\n@if (a)\n{\n  <text>2</text>\n}\n  @c\n",
        "<b>1</b>\n\n@if (a)\n{\n  <text>2</text>\n}\n\n@c\n")]
    [InlineData(
        "<b>1</b>\n@if (a)\n{\n  <text>2</text>\n}\n@c\n",
        "<b>1</b>\n\n@if (a)\n{\n  <text>2</text>\n}\n@c\n")]
    [InlineData(
        "<b>1</b>\n@if (a)\n{\n  <text>2</text>\n} @c\n",
        "<b>1</b>\n\n@if (a)\n{\n  <text>2</text>\n}\n\n@c\n")]
    [InlineData(
        "  @Model.A\n<b>1</b>\n",
        "\n@Model.A\n<b>1</b>\n")]
    // Valid, and once left as a whole.
    [InlineData(
        "<p>if a < b then</p>",
        "<p>if a < b then</p>")]
    [InlineData(
        "@model A\n  <b>1</b>",
        "@model A\n\n<b>1</b>")]
    [InlineData(
        "<br /> @Model.A",
        "<br/>\n@Model.A")]
    [InlineData(
        "<span></span> @Model.A",
        "<span></span>\n@Model.A")]
    // Text in the strings of a directive.
    [InlineData(
        "@attribute  [A(\"1  2\")]\n<b>1</b>",
        "@attribute [A(\"1  2\")]\n<b>1</b>")]
    // A tag among the attributes ends the tag to a browser.
    [InlineData(
        "<b>1</b><p @if (a) { <i>1</i> }title=\"2\"&nbsp;>3</p>",
        "<b>1</b><p @if (a) { <i>1</i> }title=\"2\"&nbsp;>3</p>")]
    [InlineData(
        "@inject B X\n@inject A X\n@inject C Y\n<b>1</b>",
        "@inject B X\n@inject A X\n@inject C Y\n<b>1</b>")]
    [InlineData(
        "@page   \"/a  b/{id}\"\n<b>1</b>",
        "@page \"/a  b/{id}\"\n<b>1</b>")]
    public void ExpressionsAndDirectives(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view).Text);

    // An element that keeps its whitespace, opened or closed where the parser sees no pair.
    [Theory]
    [InlineData(
        "<div>\n@if (a)\n{\n  @:<p style=\"white-space: pre\">\n}\n1   2 <p>3   4</p>\n</div>\n",
        "<div>\n@if (a)\n{\n  @:<p style=\"white-space: pre\">\n}\n1   2 <p>3   4</p>\n</div>\n")]
    [InlineData(
        "@Html.Raw(\"<div style='white-space: pre'>\")\n1   2\n  <p>3   4</p>\n@Html.Raw(\"</div>\")\n",
        "@Html.Raw(\"<div style='white-space: pre'>\")\n1   2\n  <p>3   4</p>\n@Html.Raw(\"</div>\")\n")]
    [InlineData(
        "<p>@Html.Raw(\"<b style='white-space: nowrap'>\")1   2@Html.Raw(\"</b>\")</p>\n",
        "<p>\n  @Html.Raw(\"<b style='white-space: nowrap'>\")1\n  2@Html.Raw(\"</b>\")\n</p>\n")]
    [InlineData(
        "<p>@Html.Raw(\"<b style='white-space: pre'>1  2</b>\")3   4</p>\n",
        "<p>@Html.Raw(\"<b style='white-space: pre'>1  2</b>\")3 4</p>\n")]
    [InlineData(
        "<div>\n<h@(a) style=\"white-space: pre\">1   2</h@(a)>\n3   4</div>\n",
        "<div>\n<h@(a) style=\"white-space: pre\">1   2</h@(a)>\n3   4</div>\n")]
    [InlineData(
        "@if (a)\n{\n  @:<pre class=\"x\">\n}\nelse\n{\n  @:<pre>\n}\n1   2\n   3\n</pre>\n",
        "@if (a)\n{\n  @:<pre class=\"x\">\n}\nelse\n{\n  @:<pre>\n}\n1   2\n   3\n</pre>\n")]
    [InlineData(
        "@if (a)\n{\n  @:<script>\n}\na(\"1   2\"); // b\nc();\n</script>\n<p> 3 </p>\n",
        "@if (a)\n{\n  @:<script>\n}\na(\"1   2\"); // b\nc();\n</script>\n\n<p>\n  3\n</p>\n")]
    [InlineData(
        "@if (a)\n{\n  @:<style>\n}\na   { }\n  b { content: \"x   y\" }\n</style>\n",
        "@if (a)\n{\n  @:<style>\n}\na   { }\n  b { content: \"x   y\" }\n</style>\n")]
    [InlineData(
        "<p> 1 </p>\n<textarea>\n1   2\n   3\n\n\n",
        "<p>\n  1\n</p>\n\n<textarea>\n1   2\n   3\n\n\n")]
    public void KeptContentWithoutAPair(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view).Text);

    [Fact]
    [SuppressMessage(
        "Performance",
        "CA1861:Avoid constant arrays as arguments",
        Justification = "One call.")]
    public void ManyPiecesInOneViewAreAllLaidOut()
    {
        var formatted
            = Format(
                string.Concat(
                    Enumerable.Repeat(
                        "<li>@Model.A.B</li><li>@if (a) { <b>1</b> }</li>\n",
                        300)));

        Assert.NotNull(formatted.Text);

        Assert.Empty(formatted.Kept);
    }

    // Behind C# that writes to the page itself, a new indent in front of the markup would show.
    [Theory]
    [InlineData("<span>\n@{ WriteLiteral(\"$\");\n<b>5</b>\n}\n</span>\n")]
    [InlineData(
        "<span>\n@{\nHtml.RenderPartial(\"a\");\n<b>5</b>\n}\n</span>\n")]
    [InlineData(
        "<span>\n@{\nPrice();\n<b>5</b>\nvoid Price()\n{\nWriteLiteral(\"$\");\n}\n}\n</span>\n")]
    public void MarkupBehindAWriteGainsNoGap(
        string view)
        => Assert.Contains(
            ";\n<b>5</b>\n",
            Format(view).Text,
            StringComparison.Ordinal);

    // What a chain of calls starts with is a value, not a type, by the members a view has.
    [Theory]
    [InlineData(
        "@Layout.Length.ToString()",
        "@(Layout\n  .Length\n  .ToString())")]
    [InlineData(
        "@Path.Trim().ToLower()",
        "@(Path\n  .Trim()\n  .ToLower())")]
    [InlineData(
        "@Request.Trim().ToLower()",
        "@(Request.Trim()\n  .ToLower())")]
    [InlineData(
        "@page\n@Request.Trim().ToLower()",
        "@page\n@(Request\n  .Trim()\n  .ToLower())")]
    public void MembersOfTheViewAreValues(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            ViewFormatter.Format(
                view,
                new ViewOptions(),
                static valueNames => new ViewPieces(
                    CsfOptions.Default,
                    valueNames))
                .Text);

    // `[1, 2]` and its like are newer than a project's C# may be, which a view does not say.
    [Theory]
    [InlineData(
        "@{\n  int[] s = { 1, 2 };\n}\n<p>1</p>\n",
        "{\n      1,\n      2,\n    }")]
    [InlineData(
        "@functions {\n  private int[] _s = { 1, 2 };\n}\n<p>1</p>\n",
        "{\n      1,\n      2,\n    }")]
    public void NoNewerCSharpIsWrittenIntoAView(
        string view,
        string stays)
        => Assert.Contains(
            stays,
            Format(view).Text,
            StringComparison.Ordinal);

    [Theory]
    [InlineData(
        "@* @csformat-skip *@\n<b>1</b>",
        true)]
    [InlineData(
        "@model A\n@* @csformat-skip: sent as mail *@\n<b>1</b>",
        true)]
    [InlineData(
        "<b>1</b>\n@* @csformat-skip *@",
        false)]
    [InlineData(
        "<!-- @csformat-skip -->\n<b>1</b>",
        false)]
    [InlineData(
        "@* @csformat-skip-rule(a) *@\n<b>1</b>",
        false)]
    [InlineData(
        "@* not @csformat-skip *@\n<b>1</b>",
        false)]
    [InlineData(
        "<b>@@csformat-skip</b>",
        false)]
    public void TheSkipMarkerStandsInFrontOfTheFirstMarkup(
        string view,
        bool isPresent)
        => Assert.Equal(
            isPresent,
            ViewSkipMarker.IsPresent(view));

    [Theory]
    [InlineData(
        "",
        "")]
    [InlineData(
        "\n",
        "\n")]
    [InlineData(
        "<b>1</b>",
        "<b>1</b>")]
    [InlineData(
        "<b>1</b>\n\n\n",
        "<b>1</b>\n")]
    [InlineData(
        "\n\n<b>1</b>\n",
        "\n<b>1</b>\n")]
    [InlineData(
        "@model A",
        "@model A\n")]
    public void WhitespaceAtTheEdgesOfThePageIsKept(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view).Text);

    private static FormattedView Format(
        string view,
        Func<ICSharpPieces, ICSharpPieces>? wrap = null)
        => ViewFormatter.Format(
            view,
            new ViewOptions(),
            valueNames =>
            {
                ViewPieces pieces
                    = new(
                        CsfOptions.Default,
                        valueNames);

                return wrap?.Invoke(pieces)
                    ?? pieces;
            });

    /// <summary>
    /// Lays C# out as csf does, but for the piece that holds <paramref name="brokenIn"/>: it
    /// comes back as <paramref name="becomes"/>, or not at all.
    /// </summary>
    private sealed class Broken(
        ICSharpPieces pieces,
        string brokenIn,
        string? becomes = null)
        : ICSharpPieces
    {
        public string Flat(
            string expression)
            => pieces.Flat(expression);

        public string LayOut(
            string code,
            PieceKind kind,
            int margin,
            string prefix,
            int suffix)
        {
            var text
                = pieces.LayOut(
                    code,
                    kind,
                    margin,
                    prefix,
                    suffix);

            return !code.Contains(
                brokenIn,
                StringComparison.Ordinal)
                ? text
                : becomes is null
                    ? throw new UnreadableViewException("no layout")
                    : text.Replace(
                        brokenIn,
                        becomes,
                        StringComparison.Ordinal);
        }
    }
}
