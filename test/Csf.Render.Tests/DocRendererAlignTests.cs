using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

/// <summary>
/// <see cref="DocAlign"/>: the line breaks inside it start at the column where it starts,
/// its own indents counted from there (spec § 2, a list hugged to its parentheses).
/// </summary>
public class DocRendererAlignTests
{
    private readonly DocRenderer _renderer
        = new(
            indentWidth: 4,
            maxLineLength: 80);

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
