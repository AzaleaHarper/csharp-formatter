using System.Globalization;

namespace Csf.GoldenTests;

/// <summary>
/// Views made by chance from the shapes markup and C# can stand in to each other: names glued
/// to C#, end tags with something in them, elements that keep their whitespace opened in one
/// block of C# and closed in another, C# that writes to the page itself, and any whitespace, or
/// none, between all of them.
/// </summary>
internal sealed class GeneratedViews(
    int seed)
{
    private static readonly string[] Attributes
        =
        [
            "class=\"a b\"",
            "id=\"q\"",
            "title=\"@X\"",
            "data-x=\"@(i + 1)\"",
            "name=\"@Next()\"",
            "hidden",
            "value=@X",
            "href=\"/s\"",
            "style=\"a:  b\"",
            "alt='x  y'",
            "data-@X=\"@X\"",
            "data-val-@(X)=\"x\"",
            "@(X)=\"x\"",
            "@(X)@(X)",
            "@(a ? \"checked\" : \"\")",
            "lang=en",
            "@* c *@",
            "rel = \"z\"",
            "z=\"@Get(Next())\"",
            "value=@E",
            "data-y=@E",
            "@(a ? \"hidden\" : \"\")",
            "popover",
            "style=\"white-space: pre-wrap\"",
            "style=\"color: red; white-space:pre\"",
            "style=\"white-space: normal\"",
            "style='display: inline'",
            "style=\"float: left\"",
            "style=\"@S\"",
            "style=\"@(a ? \"white-space: pre\" : null)\"",
            "style=\"width: @X\"",
            "xml:space=\"preserve\"",
        ];

    private static readonly string[] Expressions
        =
        [
            "@X",
            "@Model.Name",
            "@(i + 1)",
            "@Model.Count",
            "@total",
            "@Get(\"a\")",
            "@Html.Raw(X)",
            "@(a ? X : total)",
            "@Model.Name.ToUpper().Trim().ToLower()",
        ];

    private static readonly string[] Gaps
        =
        [
            "",
            "",
            " ",
            " ",
            "\n",
            "\n",
            "\n\n",
            "\n   ",
            "\n\n\n  ",
        ];

    private static readonly string[] Heads
        =
        [
            "",
            "",
            "",
            "@model A\n",
            "@model A\n\n",
            "@model A\n  ",
            "@page \"/a  b\"\n",
        ];

    private static readonly string[] Kept
        =
        [
            "pre",
            "textarea",
            "script",
            "style",
        ];

    private static readonly string[] Lone
        =
        [
            "<br>",
            "<br/>",
            "<input value=@X/>",
            "<input value=@X>",
            "<link href=/css/>",
            "<img src=\"a\"/>",
            "<hr>",
            "<a href=/shop/>one</a>",
            "<pre> x   y\n  @X  z</pre>",
            "<textarea>a  b\n  @X</textarea>",
            "<script>\nvar x = '@X';\n   y();\n</script>",
            "<style>a  { }</style>",
            "<my-tag/>",
            "<input value=@E>",
            "<input value=@E />",
            "<input value=@X />",
            "<input id=\"b\" value=@E />",
            "<input id=\"b\" value=@X>",
            "<input value=@E disabled />",
            "<input value=@E id=\"b\">",
            "<input value=a title=\"@N\" />",
            "<input value=@N />",
            "<input title=\"@N\" value=a>",
            "<input value=a @E />",
            "<input id=\"b\" @(a ? \"checked\" : \"\") />",
            "<input @(a ? \"value=5\" : \"\") />",
            "<my-tag value=@X />",
            "<my-tag value=@E />",
            "<br id=b />",
            "<iframe src=\"a\">a  b</iframe>",
        ];

    private static readonly string[] Names
        =
        [
            "b",
            "i",
            "span",
            "a",
            "button",
            "div",
            "p",
            "ul",
            "li",
            "td",
            "section",
            "my-tag",
            "label",
            "option",
            "dialog",
        ];

    private static readonly string[] Texts
        =
        [
            "@@k",
            "<!-- c  @X -->",
            "@* c *@",
            "a < b",
            "x <5 y",
            "1 <= 2",
        ];

    private static readonly string[] Words
        =
        [
            "one",
            "two",
            "5%",
            "(x)",
            "a",
            "end.",
            "&nbsp;",
            "$",
        ];

    private static readonly string[] Writes
        =
        [
            "WriteLiteral(\"$\");",
            "Html.RenderPartial(\"p\");",
            "i++;",
            "F#(); void F#() { WriteLiteral(\"$\"); }",
            "ViewData[\"a\"] = \"x  y\";",
        ];

    // What stands between `<` and `>` in a text and is no tag.
    private static readonly string[] Bracketed
        =
        [
            "<https://a.example/b>",
            "<name@@host.example>",
            "List<string>",
            "<title>",
            "<your name>",
        ];

    private int _blocks;

    private int _names;

    // The same views on every system and in every version of .NET.
    private uint _state
        = (uint)seed;

    public string Next()
        => $"{One(Heads)}{(Below(8)
            == 0
            ? Text()
            : Content(
                Below(3)
                    + 1,
                5))}";

    // Without a tag of HTML in it, or as XML, where each character counts.
    private string Text()
        => Below(4) switch
        {
            0 => $"<?xml version=\"1.0\"?>\n<rss>\n{Lines(
                "<link>http://a.example</link>",
                "<p>x</p>",
                "<title>a  b</title>",
                "<source/>")}</rss>\n",
            1 => Lines(Bracketed),
            _ => Lines(),
        };

    private string Lines(
        params string[] others)
        => Some(
            7,
            () => One(
                [
                    One(Words),
                    One(Expressions),
                    "  w  w",
                    $"@if (a)\n{{\n    @:{One(Words)} {One(Expressions)}\n}}\n",
                    $"@foreach (var y{Number()} in L) {{\n@:{One(Words)}\n}}\n",
                    "@{ i++; }\n",
                    $"@if (k) {{ <text>\n {One(Words)}\n\n</text> }}",
                    ..others,
                ])
                + One(Gaps),
            "");

    private string Content(
        int depth,
        int most)
        => Some(
            most,
            () => Below(20) switch
            {
                < 6 => One(Words),
                < 10 => One(Expressions),
                < 15 when depth > 0 => Element(depth),
                < 19 when depth > 0 => Block(depth),
                // Razor takes no lone `<` in a block of C#.
                _ => Texts[
                    Below(
                        _blocks == 0
                            ? Texts.Length
                            : 3)],
            }
                + One(Gaps),
            One(Gaps));

    private string Element(
        int depth)
    {
        var name
            = One(Names);

        var start
            = $"<{name}{(Below(2) == 0 ? "" : Attribute())}{(Below(3) == 0 ? Attribute() : "")}>{Content(
                depth - 1,
                4)}";

        return Below(16) switch
        {
            0 => $"<h@(i){Attribute()}>{Content(
                depth - 1,
                2)}</h@(i)>",
            1 => $"{start}</{name}\n  >",
            2 => $"{start}</{name}/>",
            3 => $"{start}</{name} foo=\"1\">",
            < 7 => One(Lone),
            _ => $"{start}</{name}>",
        };
    }

    private string Attribute()
        => $"{One(
            " ",
            " ",
            "\n  ")}{One(Attributes)}";

    private string Block(
        int depth)
        => Below(14) switch
        {
            0 => $"@if (a) {{{Body(depth)}}}\nelse\n{{{Body(depth)}}}",
            1 => $"@foreach (var y{Number()} in L) {{{Body(depth)}}}",
            2 => $"@switch (i)\n{{\n  case 2:\n{Body(depth)}\n break;\n case 1: {Body(depth)} break;\n  default:\n {Body(depth)}\n    break;\n}}",
            3 => Unique(
                $"@for (var n# = 0; n# < 3; n#++) {{ if (n# == 1) {{ {One(
                    "continue;",
                    "break;")} }}\n{Body(depth)}}}"),
            4 => $"@while (i++ < 4)\n{{{Body(depth)}}}",
            5 => $"@try {{{Body(depth)}}}\ncatch (System.Exception)\n{{ {Body(depth)} }} finally {{{Body(depth)}}}",
            6 => $"@using (Html.BeginForm()) {{{Body(depth)}}}",
            7 => Unique(
                $"@{{ F#();\n{Body(depth)}\n void F#() {{ {Body(depth)} }} }}"),
            8 => $"@if (a)\n{{\n  @:<{One(Kept)} class=\"x\">\n}}\none   two\n   @X\n   three\n",
            9 => Paired(
                One(Kept)),
            10 or 11 => $"@{{{Body(depth)}}}",
            _ => $"@if (a)\n{{{Body(depth)}}}",
        };

    private string Body(
        int depth)
    {
        _blocks++;

        var body
            = Some(
                2,
                () => Statement(depth)
                    + One(
                        " ",
                        "\n",
                        "\n  ",
                        "\n\n    "),
                One(
                    " ",
                    "\n",
                    "\n  "));

        _blocks--;

        return body;
    }

    private string Some(
        int most,
        Func<string> next,
        string text)
    {
        for (var count
                 = Below(most)
                 + 1;
             count > 0;
             count--)
        {
            text
                += next();
        }

        return text;
    }

    private string Statement(
        int depth)
        => Below(12) switch
        {
            0 or 1 => $"@:{One(Words)}{One(
                " ",
                "  ")}{One(Expressions)}\n",
            2 or 3 => $"<text>{Content(
                depth - 1,
                3)}</text>",
            4 => $"{One(Expressions)}\n",
            5 or 6 => Unique(
                One(Writes)),
            7 when depth > 0 => $"if (b)\n{{{Body(depth - 1)}}}",
            8
                when depth > 0
                => $"foreach (var x{Number()} in L)\n{{{Body(depth - 1)}}}",
            9 => "@* note *@",
            _ => Element(depth),
        };

    private string One(
        params string[] choices)
        => choices[
            Below(choices.Length)];

    private int Below(
        int count)
    {
        _state
            = unchecked(_state * 1664525
                + 1013904223);

        return (int)((_state >> 8)
            % count);
    }

    private string Unique(
        string code)
        => code.Replace(
            "#",
            Number(),
            StringComparison.Ordinal);

    private string Number()
        => (_names++)
            .ToString(CultureInfo.InvariantCulture);

    private static string Paired(
        string name)
        => $"@if (k)\n{{\n@:<{name}>\n}}\none   two\n\n\n @X\n@if (k)\n{{\n@:</{name}>\n}}\n";
}
