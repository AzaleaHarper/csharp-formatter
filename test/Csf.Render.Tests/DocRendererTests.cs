using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

public class DocRendererTests
{
    private readonly DocRenderer _renderer
        = new(
            indentWidth: 4,
            maxLineLength: 80);

    [Fact]
    public void A_Break_Before_Tail_Breaks_The_Head_Too_When_It_Is_Too_Long_Alone_And_Puts_The_Tail_Below_Its_Items()
    {
        // 78 + "<arg>" does not fit alone: the head's group breaks as well, the name still
        // on a line of its own, one level deeper than the head's items.
        Assert
            .Equal(
                $"{new string('h', 78)}<\n    arg>\n        name;",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                BreakBeforeTail(
                                    new DocConcat(
                                        [
                                            Text(
                                                'h',
                                                78),
                                            new DocGroup(
                                                new DocConcat(
                                                    [
                                                        new DocText(
                                                            "<"),
                                                        new DocIndent(
                                                            1,
                                                            new DocConcat(
                                                                [
                                                                    new DocLine(
                                                                        LineMode.SoftLine),
                                                                    new DocText(
                                                                        "arg>"),
                                                                ])),
                                                    ])),
                                        ]),
                                    new DocText(
                                        "name")),
                                new DocText(
                                    ";"),
                            ])));
    }

    [Fact]
    public void A_Break_Before_Tail_Breaks_When_What_Follows_Runs_The_Line_Long()
    {
        // One column more after it, and the tail goes to the next line, one level in.
        Assert
            .Equal(
                $"{new string('h', 30)}\n    {new string('t', 30)}{new string('r', 20)}",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                BreakBeforeTail(
                                    Text(
                                        'h',
                                        30),
                                    Text(
                                        't',
                                        30)),
                                Text(
                                    'r',
                                    20),
                            ])));
    }

    [Fact]
    public void A_Break_Before_Tail_In_A_Flat_Group_Is_One_Line_And_Counts_Its_Space()
    {
        // Measured flat inside a group: 39 + space + 40 = 80 fits. One more column and the
        // group cannot stay flat, so the break before the tail is judged as in any breaking
        // line: the tail moves down.
        Assert
            .Equal(
                $"{new string('h', 39)} {new string('t', 40)}",
                _renderer
                    .Render(
                        new DocGroup(
                            BreakBeforeTail(
                                Text(
                                    'h',
                                    39),
                                Text(
                                    't',
                                    40)))));

        Assert
            .Equal(
                $"{new string('h', 40)}\n    {new string('t', 40)}",
                _renderer
                    .Render(
                        new DocGroup(
                            BreakBeforeTail(
                                Text(
                                    'h',
                                    40),
                                Text(
                                    't',
                                    40)))));
    }

    [Fact]
    public void A_Break_Before_Tail_Keeps_The_Head_Whole_When_It_Fits_Alone()
    {
        // The head's group is judged with the line ending after the head: 75 columns fit,
        // so the type stays whole above the name.
        Assert
            .Equal(
                $"{new string('h', 70)}<arg>\n    name;",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                BreakBeforeTail(
                                    new DocConcat(
                                        [
                                            Text(
                                                'h',
                                                70),
                                            new DocGroup(
                                                new DocConcat(
                                                    [
                                                        new DocText(
                                                            "<"),
                                                        new DocIndent(
                                                            1,
                                                            new DocConcat(
                                                                [
                                                                    new DocLine(
                                                                        LineMode.SoftLine),
                                                                    new DocText(
                                                                        "arg>"),
                                                                ])),
                                                    ])),
                                        ]),
                                    new DocText(
                                        "name")),
                                new DocText(
                                    ";"),
                            ])));
    }

    [Fact]
    public void A_Break_Before_Tail_Stays_On_One_Line_When_The_Tail_Would_Not_Fit_On_Its_Own()
    {
        // A 77-column name does not fit after a 4-column indent either: breaking gains
        // nothing, so the line stays whole (a test method's long name).
        Assert
            .Equal(
                $"void {new string('t', 77)}",
                _renderer
                    .Render(
                        BreakBeforeTail(
                            new DocText(
                                "void"),
                            Text(
                                't',
                                77))));
    }

    [Fact]
    public void A_Break_Before_Tail_Stays_On_One_Line_While_It_Fits()
    {
        // 30 + space + 30 + the 19 after it on the line: 80 columns.
        Assert
            .Equal(
                $"{new string('h', 30)} {new string('t', 30)}{new string('r', 19)}",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                BreakBeforeTail(
                                    Text(
                                        'h',
                                        30),
                                    Text(
                                        't',
                                        30)),
                                Text(
                                    'r',
                                    19),
                            ])));
    }

    [Fact]
    public void A_Break_Before_Tail_Whose_Tail_Stays_Breaks_A_Head_Too_Long_Alone_And_Keeps_The_Tail_After_It()
    {
        // 78 + "<arg>" does not fit alone: the head's group breaks, and the tail stays on the
        // head's last line (her ruling 2026-12-14: a parameter's name never wraps).
        Assert
            .Equal(
                $"{new string('h', 78)}<\n    arg> name;",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                StayingTail(
                                    HeadWithGroup(
                                        78),
                                    new DocText(
                                        "name")),
                                new DocText(
                                    ";"),
                            ])));
    }

    [Fact]
    public void A_Break_Before_Tail_Whose_Tail_Stays_Keeps_The_Head_Whole_And_The_Tail_On_Its_Line()
    {
        // The head fits alone (75 columns), so it stays whole, and the tail stays beside it,
        // past 80; the same node without TailStays puts the tail below the head.
        Assert
            .Equal(
                $"{new string('h', 70)}<arg> name;",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                StayingTail(
                                    HeadWithGroup(
                                        70),
                                    new DocText(
                                        "name")),
                                new DocText(
                                    ";"),
                            ])));

        Assert
            .Equal(
                $"{new string('h', 70)}<arg>\n    name;",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                BreakBeforeTail(
                                    HeadWithGroup(
                                        70),
                                    new DocText(
                                        "name")),
                                new DocText(
                                    ";"),
                            ])));
    }

    // h * width, then a group: "<" and, one level in after a soft line, "arg>".
    private static DocConcat HeadWithGroup(
        int width)
        => new(
            [
                Text(
                    'h',
                    width),
                new DocGroup(
                    new DocConcat(
                        [
                            new DocText(
                                "<"),
                            new DocIndent(
                                1,
                                new DocConcat(
                                    [
                                        new DocLine(
                                            LineMode.SoftLine),
                                        new DocText(
                                            "arg>"),
                                    ])),
                        ])),
            ]);

    [Fact]
    public void A_Break_Before_Tail_Whose_Tail_Stays_Stays_On_One_Line_While_It_Fits()
    {
        Assert
            .Equal(
                $"{new string('h', 30)} {new string('t', 30)}",
                _renderer
                    .Render(
                        StayingTail(
                            Text(
                                'h',
                                30),
                            Text(
                                't',
                                30))));
    }

    [Fact]
    public void A_Directive_First_In_The_File_Leaves_No_Empty_First_Line()
    {
        // With no line before it, the column-zero line's newline would be the whole
        // first line of the file: `#nullable enable` at the top of a file came out
        // below an empty line.
        DocConcat docConcat
            = new(
                [
                    DocColumnZeroLine.Instance,
                    new DocText(
                        "#nullable enable"),
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "class C { }"),
                ]);

        Assert
            .Equal(
                "#nullable enable\nclass C { }",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void A_First_Line_Choice_Counts_What_Follows_On_Its_Line()
    {
        // 76 columns fit alone; with the five after them on the line they do not.
        Assert
            .Equal(
                "otherabcde",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                new DocFirstLineChoice(
                                    Otherwise: new DocText(
                                        "other"),
                                    WhenFirstLineFits: new DocText(
                                        new string(
                                            'x',
                                            76))),
                                new DocText(
                                    "abcde"),
                            ])));
    }

    [Fact]
    public void A_First_Line_Choice_Reads_A_Group_Not_Forced_To_Break_Flat()
    {
        // As a flat group reads it: the group after "head(" is measured flat, 86 columns,
        // so the first line does not fit, though the group could break.
        Assert
            .Equal(
                "other",
                _renderer
                    .Render(
                        new DocFirstLineChoice(
                            Otherwise: new DocText(
                                "other"),
                            WhenFirstLineFits: new DocConcat(
                                [
                                    new DocText(
                                        "head("),
                                    new DocGroup(
                                        new DocConcat(
                                            [
                                                new DocLine(
                                                    LineMode.Soft),
                                                new DocText(
                                                    new string(
                                                        'x',
                                                        80)),
                                            ])),
                                ]))));
    }

    [Fact]
    public void A_First_Line_Choice_Takes_Its_First_Option_When_Only_A_Later_Line_Runs_Long()
    {
        // The first line, 76 columns up to its hard line, fits; the 100-column line after
        // it does not count.
        Assert
            .Equal(
                $"{new string('x', 70)} Head(\n{new string('y', 100)}",
                _renderer
                    .Render(
                        new DocFirstLineChoice(
                            Otherwise: new DocText(
                                "other"),
                            WhenFirstLineFits: new DocConcat(
                                [
                                    new DocText(
                                        new string(
                                            'x',
                                            70)),
                                    new DocText(
                                        " Head("),
                                    new DocLine(
                                        LineMode.Hard),
                                    new DocText(
                                        new string(
                                            'y',
                                            100)),
                                ]))));
    }

    [Fact]
    public void A_First_Line_Choice_Takes_The_Other_Option_When_Its_First_Line_Runs_Long()
    {
        Assert
            .Equal(
                "other",
                _renderer
                    .Render(
                        new DocFirstLineChoice(
                            Otherwise: new DocText(
                                "other"),
                            WhenFirstLineFits: new DocConcat(
                                [
                                    new DocText(
                                        new string(
                                            'x',
                                            81)),
                                    new DocLine(
                                        LineMode.Hard),
                                    new DocText(
                                        "y"),
                                ]))));
    }

    [Fact]
    public void A_Group_Before_A_Break_Before_Tail_Reads_The_Line_As_Ending_After_The_Head()
    {
        // In a breaking line the group ahead of it measures its head, then the line's end,
        // as the break will be taken: 40 + 30 fit, so the group stays flat and the tail
        // moves down. Counting the tail as well (101 columns) would have broken the group.
        Assert
            .Equal(
                $"{new string('g', 40)}{new string('h', 30)}\n    {new string('t', 30)}",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                new DocGroup(
                                    new DocConcat(
                                        [
                                            Text(
                                                'g',
                                                40),
                                            new DocLine(
                                                LineMode.SoftLine),
                                        ])),
                                BreakBeforeTail(
                                    Text(
                                        'h',
                                        30),
                                    Text(
                                        't',
                                        30)),
                            ])));
    }

    private static DocBreakBeforeTail BreakBeforeTail(
        Doc head,
        Doc tail)
        => new(
            Head: head,
            Tail: tail);

    [Fact]
    public void A_Group_Before_A_Break_Before_Tail_Whose_Tail_Stays_Counts_The_Tail_On_Its_Line()
    {
        // The tail never moves, so the line runs on through it: 40 + 20 + 1 + 25 = 86 columns
        // flat, and the group before it breaks. Read as a tail that could move, the line would
        // end after the head at 60 columns and the group would stay flat, 86 columns wide.
        Assert
            .Equal(
                $"{new string('a', 20)}\n{new string('b', 20)}{new string('h', 20)} {new string('t', 25)}",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                new DocGroup(
                                    new DocConcat(
                                        [
                                            Text(
                                                'a',
                                                20),
                                            new DocLine(
                                                LineMode.SoftLine),
                                            Text(
                                                'b',
                                                20),
                                        ])),
                                StayingTail(
                                    Text(
                                        'h',
                                        20),
                                    Text(
                                        't',
                                        25)),
                            ])));
    }

    private static DocText Text(
        char character,
        int count)
        => new(
            new string(
                character,
                count));

    private static DocBreakBeforeTail StayingTail(
        Doc head,
        Doc tail)
        => new(
            Head: head,
            Tail: tail,
            TailStays: true);

    [Fact]
    public void A_Group_In_The_Option_A_First_Line_Choice_Takes_Decides_For_Itself()
    {
        // The option taken renders in the enclosing mode, not flat: the group on its second
        // line, 82 columns flat, still breaks.
        Assert
            .Equal(
                $"head(\n{new string('x', 70)}\nabcdefghijk",
                _renderer
                    .Render(
                        new DocFirstLineChoice(
                            Otherwise: new DocText(
                                "other"),
                            WhenFirstLineFits: new DocConcat(
                                [
                                    new DocText(
                                        "head("),
                                    new DocLine(
                                        LineMode.Hard),
                                    new DocGroup(
                                        new DocConcat(
                                            [
                                                new DocText(
                                                    new string(
                                                        'x',
                                                        70)),
                                                new DocLine(
                                                    LineMode.Soft),
                                                new DocText(
                                                    "abcdefghijk"),
                                            ])),
                                ]))));
    }

    [Fact]
    public void A_Line_Comment_After_The_Group_Does_Not_Count()
    {
        // A comment stays as written: the 75-column group and its ");" fit, so the
        // comment that runs the line long makes nothing wrap.
        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)} abcd); // a note that runs well past the width",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                GroupThen(
                                    ");"),
                                new DocText(
                                    " "),
                                new DocText(
                                    "// a note that runs well past the width"),
                            ])));
    }

    [Theory]
    [InlineData("\"\"\"\n# Title\n\nSome text.\n\n## Section\n\"\"\"")]
    [InlineData("\"\"\"\nfirst\n\n\n\nsecond\n\"\"\"")]
    [InlineData("@\"trailing   \nspaces   \nkept\"")]
    [InlineData("\"\"\"\n    #region kept\n\n    text\n    \"\"\"")]
    public void A_Literals_Own_Lines_Pass_Through_The_Text_Passes_Unchanged(
        string literal)
    {
        // A blank line next to a `#` line, a run of blank lines, trailing spaces: inside a
        // literal each is content, and the text passes changed it (2026-12-12).
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "var s = "),
                    new DocText(
                        literal),
                    new DocText(
                        ";"),
                ]);

        Assert
            .Equal(
                $"var s = {literal};",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void An_If_Break_With_A_Group_Id_Follows_A_Group_That_Stayed_Flat()
    {
        DocGroupId id
            = new();

        DocConcat doc
            = new(
                [
                    new DocGroup(
                        new DocConcat(
                            [
                                new DocText(
                                    "a"),
                                new DocLine(
                                    LineMode.Soft),
                                new DocText(
                                    "b"),
                            ]),
                        Id: id),
                    new DocIfBreak(
                        GroupId: id,
                        WhenBroken: new DocText(
                            " broke"),
                        WhenFlat: new DocText(
                            " flat")),
                    new DocLine(
                        LineMode.Hard),
                ]);

        Assert
            .Equal(
                "a b flat\n",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void An_If_Break_With_A_Group_Id_Follows_That_Group()
    {
        // The named group breaks (90 columns); the if-break after it, outside the group,
        // takes its broken branch though its own enclosing mode is the top level's.
        DocGroupId id
            = new();

        DocConcat doc
            = new(
                [
                    new DocGroup(
                        new DocConcat(
                            [
                                new DocText(
                                    new string(
                                        'x',
                                        70)),
                                new DocLine(
                                    LineMode.Soft),
                                new DocText(
                                    new string(
                                        'y',
                                        19)),
                            ]),
                        Id: id),
                    new DocIfBreak(
                        GroupId: id,
                        WhenBroken: new DocText(
                            " broke"),
                        WhenFlat: new DocText(
                            " flat")),
                ]);

        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)}\n{new string(
                    'y',
                    19)} broke",
                _renderer
                    .Render(
                        doc));
    }

    [Fact]
    public void ColumnZeroLine_Drops_To_Column_Zero_Ignoring_Indent()
    {
        // A directive renders flush at column 0 even when nested under an indent —
        // contrast Indent_Adds_Spaces_After_Hard_Line, where a normal hard line picks
        // up the surrounding indent.
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        2,
                        new DocConcat(
                            [
                                DocColumnZeroLine.Instance,
                                new DocText(
                                    "#pragma warning disable"),
                            ])),
                ]);

        Assert
            .Equal(
                "a\n#pragma warning disable",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void Concat_Renders_In_Order()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocText(
                        "b"),
                    new DocText(
                        """c""")
                ]);

        Assert
            .Equal(
                "abc",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void Empty_Renders_To_Empty_String()
    {
        Assert
            .Equal(
                "",
                _renderer
                    .Render(
                        DocEmpty.Instance));
    }

    [Fact]
    public void Group_Breaks_When_It_Doesnt_Fit()
    {
        DocText docText
            = new(
                new string(
                    'x',
                    90));

        DocGroup docGroup
            = new(
                new DocConcat(
                    [
                        docText,
                        new DocLine(
                            LineMode.Soft),
                        new DocText(
                            """b""")
                    ]));

        // 90 chars then a soft line - doesn't fit, must break
        Assert
            .Equal(
                $"{new string(
                    'x',
                    90)}\nb",
                _renderer
                    .Render(
                        docGroup));
    }

    [Fact]
    public void Group_Breaks_When_The_Text_After_It_Runs_Past_The_Width()
    {
        // The group alone is 75 columns and fits; with the 10 columns written straight
        // after it on the same line, the line would be 85, so the group breaks.
        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)}\nabcd) is Foo;",
                _renderer
                    .Render(
                        GroupThen(
                            ") is Foo;")));
    }

    [Fact]
    public void Group_Stays_Flat_When_It_Fits()
    {
        // 2 chars; far under 80
        DocGroup docGroup
            = new(
                new DocConcat(
                    [
                        new DocText(
                            "a"),
                        new DocLine(
                            LineMode.Soft),
                        new DocText(
                            """b""")
                    ]));

        Assert
            .Equal(
                "a b",
                _renderer
                    .Render(
                        docGroup));
    }

    [Fact]
    public void Group_Stays_Flat_When_The_Text_After_It_Fits()
    {
        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)} abcd);",
                _renderer
                    .Render(
                        GroupThen(
                            ");")));
    }

    [Fact]
    public void Hard_Line_Always_Breaks()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        """b""")
                ]);

        Assert
            .Equal(
                "a\nb",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void IfBreak_Picks_WhenBroken_When_Group_Breaks()
    {
        DocGroup docGroup
            = new(
                new DocConcat(
                    [
                        new DocText(
                            "["),
                        new DocLine(
                            LineMode.SoftLine),
                        new DocText(
                            "1"),
                        new DocIfBreak(
                            WhenBroken: new DocText(
                                ","),
                            WhenFlat: DocEmpty.Instance),
                        new DocLine(
                            LineMode.SoftLine),
                        new DocText(
                            "]"),
                    ]),
                ShouldBreak: true);

        Assert
            .Equal(
                "[\n1,\n]",
                _renderer
                    .Render(
                        docGroup));
    }

    [Fact]
    public void IfBreak_Picks_WhenFlat_When_Group_Stays_Flat()
    {
        DocGroup docGroup
            = new(
                new DocConcat(
                    [
                        new DocText(
                            "["),
                        new DocText(
                            "1"),
                        new DocIfBreak(
                            WhenBroken: new DocText(
                                ","),
                            WhenFlat: DocEmpty.Instance),
                        new DocText(
                            "]"),
                    ]));

        Assert
            .Equal(
                "[1]",
                _renderer
                    .Render(
                        docGroup));
    }

    [Fact]
    public void Indent_Adds_Spaces_After_Hard_Line()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    """b""")
                            ])),
                ]);

        Assert
            .Equal(
                "a\n    b",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void Nested_Group_Stays_Flat_Inside_Flat_Outer()
    {
        // outer fits flat → inner must stay flat regardless of its own measurement
        DocGroup inner
            = new(
                new DocConcat(
                    [
                        new DocText(
                            "("),
                        new DocLine(
                            LineMode.Soft),
                        new DocText(
                            ")"),
                    ]));

        DocGroup outer
            = new(
                new DocConcat(
                    [
                        new DocText(
                            "a"),
                        new DocText(
                            " "),
                        inner,
                    ]));

        // The whole thing fits in 80 cols, so outer goes flat. Inner must also be flat.
        // If the bug is present, inner could independently decide to break and we'd get a newline.
        Assert
            .Equal(
                "a ( )",
                _renderer
                    .Render(
                        outer));
    }

    [Fact]
    public void Normalizer_Blank_Line_In_A_Text_Stays_Blank()
    {
        // Two normalizer line breaks in a row leave an empty line: no indent left on it.
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "x"),
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "a\r\n\r\nb"),
                            ])),
                ]);

        Assert
            .Equal(
                "x\n    a\n\n    b",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void Normalizer_Line_Break_In_A_Text_Continues_At_The_Current_Indent()
    {
        // Roslyn-normalized text ends its own lines with \r\n; each continues on a new
        // line at the surrounding indent, keeping the text's relative indentation.
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        2,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "x => new[]\r\n{\r\n    x,\r\n}"),
                            ])),
                ]);

        Assert
            .Equal(
                "a\n        x => new[]\n        {\n            x,\n        }",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void Outdent_Subtracts_From_Indent()
    {
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a"),
                    new DocIndent(
                        2,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "b"),
                                new DocOutdent(
                                    1,
                                    new DocConcat(
                                        [
                                            new DocLine(
                                                LineMode.Hard),
                                            new DocText(
                                                """c""")
                                        ])),
                            ])),
                ]);

        // a, then indent 2, then b at col 8, then outdent 1 (so net indent 1) then c at col 4
        Assert
            .Equal(
                "a\n        b\n    c",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void ShouldBreak_Forces_Break_Even_If_It_Fits()
    {
        DocGroup docGroup
            = new(
                new DocConcat(
                    [
                        new DocText(
                            "a"),
                        new DocLine(
                            LineMode.Soft),
                        new DocText(
                            """b""")
                    ]),
                ShouldBreak: true);

        Assert
            .Equal(
                "a\nb",
                _renderer
                    .Render(
                        docGroup));
    }

    [Fact]
    public void Spaces_Before_More_Code_Count()
    {
        // The same spaces followed by code on the line do count: 77 + 4 + 1 = 82.
        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)}\nabcd);    y",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                GroupThen(
                                    ");"),
                                new DocText(
                                    "    "),
                                new DocText(
                                    "y"),
                            ])));
    }

    [Fact]
    public void Spaces_Before_The_Line_Break_Do_Not_Count()
    {
        // 75 + ");" + "   " is 80 columns, but the three trailing spaces are stripped:
        // the line is 77 and the group stays flat.
        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)} abcd);\nnext",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                GroupThen(
                                    ");"),
                                new DocText(
                                    "    "),
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "next"),
                            ])));
    }

    [Fact]
    public void Text_After_The_Next_Line_Break_Does_Not_Count()
    {
        // Only the rest of the group's own line is measured: the 90 columns after the
        // hard line are on the next line.
        Assert
            .Equal(
                $"{new string(
                    'x',
                    70)} abcd\n{new string(
                    'y',
                    90)}",
                _renderer
                    .Render(
                        new DocConcat(
                            [
                                GroupThen(
                                    ""),
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    new string(
                                        'y',
                                        90)),
                            ])));
    }

    /// <summary>
    /// A 75-column group (70 x's, a soft line, "abcd") followed in the same concat by
    /// <paramref name="after"/>.
    /// </summary>
    private static DocConcat GroupThen(
        string after)
        => new(
            [
                new DocGroup(
                    new DocConcat(
                        [
                            new DocText(
                                new string(
                                    'x',
                                    70)),
                            new DocLine(
                                LineMode.Soft),
                            new DocText(
                                "abcd"),
                        ])),
                new DocText(
                    after),
            ]);

    [Fact]
    public void Text_Passes_Still_Apply_Around_A_Literal()
    {
        // Outside the literal: trailing spaces go, a run of blank lines collapses to one, and
        // no blank line stays next to a directive.
        DocConcat docConcat
            = new(
                [
                    new DocText(
                        "a   "),
                    new DocLine(
                        LineMode.Hard),
                    new DocBlankLine(),
                    new DocBlankLine(),
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "var s = \"\"\"\n# kept\n\nkept\n\"\"\";"),
                    new DocLine(
                        LineMode.Hard),
                    new DocBlankLine(),
                    DocColumnZeroLine.Instance,
                    new DocText(
                        "#pragma warning restore CS0618"),
                ]);

        Assert
            .Equal(
                "a\n\nvar s = \"\"\"\n# kept\n\nkept\n\"\"\";\n#pragma warning restore CS0618",
                _renderer
                    .Render(
                        docConcat));
    }

    [Fact]
    public void Text_Renders_Verbatim()
    {
        Assert
            .Equal(
                "hello",
                _renderer
                    .Render(
                        new DocText(
                            "hello")));
    }

    [Fact]
    public void Token_Line_Break_In_A_Text_Stays_Verbatim()
    {
        // A bare \n is a token's own line (a verbatim string's) and must not move.
        DocConcat docConcat
            = new(
                [
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    "@\"one\ntwo\""),
                            ])),
                ]);

        Assert
            .Equal(
                "\n    @\"one\ntwo\"",
                _renderer
                    .Render(
                        docConcat));
    }
}
