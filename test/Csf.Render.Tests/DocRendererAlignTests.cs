using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

/// <summary>
/// <see cref="DocAlign"/>: the line breaks inside it start at the column where it starts,
/// its own indents counted from there (spec § 2, a list hugged to its parentheses); and
/// <see cref="DocFirstFit"/>, which falls back to `(` ending its line where lining up would
/// pass the width.
/// </summary>
public class DocRendererAlignTests
{
    private readonly DocRenderer _renderer
        = new(
            indentWidth: 4,
            maxLineLength: 80);

    [Fact]
    public void A_First_Fit_Counts_What_Follows_On_Its_Last_Line()
    {
        // The hugged lines fit, 60 + 1 + 15 = 76 columns, but the 10 columns after it on the
        // last line do not.
        Assert.Equal(
            $"{new string('h', 60)}(\n    a,\n    {new string('i', 14)}){new string('t', 10)}",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                new string(
                                    'h',
                                    60)),
                            HuggedOrChopped(
                                "a,",
                                $"{new string('i', 14)})"),
                            new DocText(
                                new string(
                                    't',
                                    10)),
                        ])));
    }

    [Fact]
    public void A_First_Fit_Does_Not_Count_A_Line_Comment()
    {
        // The comment runs the first line past 80 columns; code alone fits, so the list hugs.
        Assert.Equal(
            $"{new string('h', 40)}(a, // {new string('c', 40)}\n{new string(' ', 41)}b)",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                new string(
                                    'h',
                                    40)),
                            new DocFirstFit(
                                Preferred: new DocConcat(
                                    [
                                        new DocText(
                                            "("),
                                        new DocAlign(
                                            new DocConcat(
                                                [
                                                    new DocText(
                                                        "a,"),
                                                    new DocText(
                                                        " "),
                                                    new DocText(
                                                        $"// {new string('c', 40)}"),
                                                    DocLine.Hard,
                                                    new DocText(
                                                        "b)"),
                                                ])),
                                    ]),
                                Fallback: new DocText(
                                    "fallback")),
                        ])));
    }

    [Fact]
    public void A_First_Fit_Falls_Back_When_A_Line_Would_Pass_The_Width_And_The_Fallback_Fits()
    {
        // Hugged, the second line would run to 60 + 1 + 30 = 91 columns; chopped it is 34.
        string item
            = new(
                'i',
                29);

        Assert.Equal(
            $"{new string('h', 60)}(\n    a,\n    {item})",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                new string(
                                    'h',
                                    60)),
                            HuggedOrChopped(
                                "a,",
                                $"{item})"),
                        ])));
    }

    [Fact]
    public void A_First_Fit_Inside_A_Fallback_Chooses_Again_From_Where_The_Fallback_Puts_It()
    {
        // The outer's preferred form runs past the width whatever the inner list chooses
        // there; its output taken back, the outer falls back to a new line one level in, and
        // the inner list, tried again from there, hugs.
        var inner
            = HuggedOrChopped(
                "a,",
                $"{new string('i', 30)})");

        Assert.Equal(
            $"{new string('h', 60)}\n    (a,\n     {new string('i', 30)})",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                new string(
                                    'h',
                                    60)),
                            new DocFirstFit(
                                Preferred: new DocConcat(
                                    [
                                        new DocText(
                                            new string(
                                                'p',
                                                30)),
                                        inner,
                                    ]),
                                Fallback: new DocIndent(
                                    1,
                                    new DocConcat(
                                        [
                                            DocLine.Hard,
                                            inner,
                                        ]))),
                        ])));
    }

    [Fact]
    public void A_First_Fit_Keeps_Its_Preferred_Form_When_Neither_Fits()
    {
        string item
            = new(
                'i',
                90);

        Assert.Equal(
            $"(a,\n {item})",
            _renderer
                .Render(
                    HuggedOrChopped(
                        "a,",
                        $"{item})")));
    }

    [Fact]
    public void A_First_Fit_Takes_Its_Preferred_Form_While_Every_Line_Fits()
        => Assert.Equal(
            $"{new string('h', 40)}(a,\n{new string(' ', 41)}b)",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                new string(
                                    'h',
                                    40)),
                            HuggedOrChopped(
                                "a,",
                                "b)"),
                        ])));

    // `(` and the two items hugged, or `(` ending its line and the items one level in.
    private static DocFirstFit HuggedOrChopped(
        string first,
        string second)
        => new(
            Preferred: new DocConcat(
                [
                    new DocText(
                        "("),
                    Aligned(
                        first,
                        second),
                ]),
            Fallback: new DocConcat(
                [
                    new DocText(
                        "("),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                DocLine.Hard,
                                new DocText(
                                    first),
                                DocLine.Hard,
                                new DocText(
                                    second),
                            ])),
                ]));

    [Fact]
    public void A_First_Fit_That_Falls_Back_Takes_Back_A_Verbatim_Newline_It_Wrote()
    {
        // The preferred form's verbatim line runs to 90 columns; the fallback's position
        // list must not keep that form's newline, or the text passes would mask a character
        // that is no newline.
        var verbatim
            = $"@\"a\n{new string('v', 89)}\"";

        Assert.Equal(
            "  x\nshort",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "  x"),
                            new DocFirstFit(
                                Preferred: new DocText(
                                    verbatim),
                                Fallback: new DocConcat(
                                    [
                                        DocLine.Hard,
                                        new DocText(
                                            "short"),
                                    ])),
                        ])));
    }

    [Fact]
    public void A_Group_Inside_An_Align_Stays_Flat_While_It_Fits()
    {
        Assert.Equal(
            "(a b)",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "("),
                            new DocAlign(
                                new DocGroup(
                                    new DocConcat(
                                        [
                                            new DocText(
                                                "a"),
                                            new DocLine(
                                                LineMode.Soft),
                                            new DocText(
                                                "b)"),
                                        ]))),
                        ])));
    }

    [Fact]
    public void A_Line_Break_After_The_Align_Returns_To_The_Levels_Indent()
    {
        Assert.Equal(
            "(a,\n b)\nc",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "("),
                            Aligned(
                                "a,",
                                "b)"),
                            DocLine.Hard,
                            new DocText(
                                "c"),
                        ])));
    }

    [Fact]
    public void A_Line_Break_Inside_Starts_At_The_Column_Where_The_Align_Starts()
    {
        Assert.Equal(
            "x\n    = (a,\n       b)",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "x"),
                            new DocIndent(
                                1,
                                new DocConcat(
                                    [
                                        DocLine.Hard,
                                        new DocText(
                                            "= ("),
                                        Aligned(
                                            "a,",
                                            "b)"),
                                    ])),
                        ])));
    }

    [Fact]
    public void A_Nested_Align_Starts_Its_Lines_At_Its_Own_Column()
    {
        Assert.Equal(
            "(a, (b,\n     c),\n d)",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "("),
                            new DocAlign(
                                new DocConcat(
                                    [
                                        new DocText(
                                            "a, ("),
                                        Aligned(
                                            "b,",
                                            "c),"),
                                        DocLine.Hard,
                                        new DocText(
                                            "d)"),
                                    ])),
                        ])));
    }

    [Fact]
    public void A_Tail_Below_Its_Head_Inside_An_Align_Is_Indented_From_The_Aligned_Column()
    {
        // 1 + 60 + 1 + 30 columns do not fit on one line: the tail goes one level past the
        // aligned column, 1 + 4.
        Assert.Equal(
            $"({new string('h', 60)}\n     {new string('t', 30)}",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "("),
                            new DocAlign(
                                new DocBreakBeforeTail(
                                    Head: new DocText(
                                        new string(
                                            'h',
                                            60)),
                                    Tail: new DocText(
                                        new string(
                                            't',
                                            30)))),
                        ])));
    }

    [Fact]
    public void An_Indent_Inside_Counts_From_The_Aligned_Column()
    {
        Assert.Equal(
            "(a(\n     b),\n c)",
            _renderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "("),
                            new DocAlign(
                                new DocConcat(
                                    [
                                        new DocText(
                                            "a("),
                                        new DocIndent(
                                            1,
                                            new DocConcat(
                                                [
                                                    DocLine.Hard,
                                                    new DocText(
                                                        "b),"),
                                                ])),
                                        DocLine.Hard,
                                        new DocText(
                                            "c)"),
                                    ])),
                        ])));
    }

    [Fact]
    public void With_Tabs_The_Level_Is_Tabs_And_The_Alignment_Spaces()
    {
        DocRenderer tabRenderer
            = new(
                indentStyle: IndentStyle.Tab,
                indentWidth: 4,
                maxLineLength: 80);

        Assert.Equal(
            "x\n\t= (a,\n\t   b)",
            tabRenderer
                .Render(
                    new DocConcat(
                        [
                            new DocText(
                                "x"),
                            new DocIndent(
                                1,
                                new DocConcat(
                                    [
                                        DocLine.Hard,
                                        new DocText(
                                            "= ("),
                                        Aligned(
                                            "a,",
                                            "b)"),
                                    ])),
                        ])));
    }

    private static DocAlign Aligned(
        string first,
        string second)
        => new(
            new DocConcat(
                [
                    new DocText(
                        first),
                    DocLine.Hard,
                    new DocText(
                        second),
                ]));
}
