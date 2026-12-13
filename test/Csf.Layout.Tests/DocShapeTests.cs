using Csf.Domain;
using Csf.Layout.Visitors;
using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Tests for <see cref="DocShape.LastLineIndent"/>: the indent of the line a Doc ends
/// on, relative to its base, read without a renderer.
/// </summary>
public class DocShapeTests
{
    private static readonly DocLine HardLine
        = new(
            LineMode.Hard);

    [Fact]
    public void A_Break_Before_A_Tail_Is_Multi_Line_When_Its_Head_Is()
        => Assert
            .True(
                DocShape
                    .IsMultiLine(
                        new DocBreakBeforeTail(
                            new DocConcat(
                                [
                                    new DocText(
                                        "Type<"),
                                    HardLine,
                                    new DocText(
                                        "Item>"),
                                ]),
                            new DocText(
                                "name"))));

    // IsMultiLine reads a break before a tail as its one-line form, a first-line choice as its
    // first option, and a column-zero line as a line break, as LastLineIndent does (2026-12-13).
    [Fact]
    public void A_Break_Before_A_Tail_Is_Multi_Line_When_Its_Tail_Is()
        => Assert
            .True(
                DocShape
                    .IsMultiLine(
                        new DocBreakBeforeTail(
                            new DocText(
                                "Type"),
                            new DocConcat(
                                [
                                    new DocText(
                                        "name"),
                                    new DocIndent(
                                        1,
                                        new DocConcat(
                                            [
                                                HardLine,
                                                new DocText(
                                                    "= value"),
                                            ])),
                                ]))));

    [Fact]
    public void A_Break_Before_A_Tail_Of_Text_Is_One_Line()
        => Assert
            .False(
                DocShape
                    .IsMultiLine(
                        new DocBreakBeforeTail(
                            new DocText(
                                "Type"),
                            new DocText(
                                "name"))));

    [Fact]
    public void A_Chopped_Chain_Ends_One_Level_In()
    {
        // `node` / `    .Kind`: the last line is the indented segment.
        Assert
            .Equal(
                1,
                DocShape
                    .LastLineIndent(
                        new DocConcat(
                            [
                                new DocText(
                                    "node"),
                                new DocIndent(
                                    1,
                                    new DocConcat(
                                        [
                                            HardLine,
                                            new DocText(
                                                ".Kind"),
                                        ])),
                            ])));
    }

    [Fact]
    public void A_Column_Zero_Line_Is_A_Line_Break()
        => Assert
            .True(
                DocShape
                    .IsMultiLine(
                        new DocConcat(
                            [
                                new DocText(
                                    "code"),
                                DocColumnZeroLine.Instance,
                                new DocText(
                                    "#endregion"),
                            ])));

    [Fact]
    public void A_Doc_With_No_Line_Break_Ends_On_Its_First_Line()
    {
        Assert
            .Null(
                DocShape
                    .LastLineIndent(
                        new DocConcat(
                            [
                                new DocText(
                                    "node"),
                                new DocText(
                                    ".Kind"),
                            ])));
    }

    [Fact]
    public void A_First_Line_Choice_Reads_As_Its_First_Option()
    {
        Assert
            .False(
                DocShape
                    .IsMultiLine(
                        new DocFirstLineChoice(
                            new DocText(
                                "flat"),
                            new DocConcat(
                                [
                                    HardLine,
                                    new DocText(
                                        "broken"),
                                ]))));

        Assert
            .True(
                DocShape
                    .IsMultiLine(
                        new DocFirstLineChoice(
                            new DocConcat(
                                [
                                    new DocText(
                                        "head("),
                                    HardLine,
                                    new DocText(
                                        "argument)"),
                                ]),
                            new DocText(
                                "other"))));
    }

    [Fact]
    public void A_Group_Reads_As_Its_Flat_Projection_Unless_Forced()
    {
        // Width-blind like IsMultiLine: a group that may stay flat takes its flat arm;
        // a forced one its broken arm.
        DocIfBreak ifBreak
            = new(
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            HardLine,
                            new DocText(
                                "a"),
                        ])),
                new DocText(
                    "a"));

        Assert
            .Null(
                DocShape
                    .LastLineIndent(
                        new DocGroup(
                            ifBreak)));

        Assert
            .Equal(
                1,
                DocShape
                    .LastLineIndent(
                        new DocGroup(
                            ifBreak,
                            ShouldBreak: true)));
    }

    [Fact]
    public void An_If_Break_Tied_To_A_Group_Reads_That_Group_As_A_Group_Is_Read()
    {
        // A named group not forced to break is read flat, so the if-break tied to it
        // takes its flat branch (no line break: null); a forced one, its broken branch.
        Assert
            .Null(
                DocShape
                    .LastLineIndent(
                        TiedToGroup(
                            shouldBreak: false)));

        Assert
            .Equal(
                1,
                DocShape
                    .LastLineIndent(
                        TiedToGroup(
                            shouldBreak: true)));
    }

    private static DocConcat TiedToGroup(
        bool shouldBreak)
    {
        DocGroupId id
            = new();

        return new DocConcat(
            [
                new DocGroup(
                    new DocText(
                        "a"),
                    Id: id,
                    ShouldBreak: shouldBreak),
                new DocIfBreak(
                    GroupId: id,
                    WhenBroken: new DocIndent(
                        1,
                        new DocConcat(
                            [
                                HardLine,
                                new DocText(
                                    "b"),
                            ])),
                    WhenFlat: new DocText(
                        " b")),
            ]);
    }

    [Fact]
    public void The_Last_Break_Decides()
    {
        // An indented block followed by a break back at the base ends at the base;
        // an outdent counts down.
        Assert
            .Equal(
                0,
                DocShape
                    .LastLineIndent(
                        new DocConcat(
                            [
                                new DocIndent(
                                    2,
                                    new DocConcat(
                                        [
                                            HardLine,
                                            new DocText(
                                                "a"),
                                        ])),
                                HardLine,
                                new DocText(
                                    "}"),
                            ])));

        Assert
            .Equal(
                -1,
                DocShape
                    .LastLineIndent(
                        new DocOutdent(
                            1,
                            new DocConcat(
                                [
                                    HardLine,
                                    new DocText(
                                        ".Kind"),
                                ]))));
    }
}
