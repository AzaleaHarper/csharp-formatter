using Csf.Domain;
using Xunit;

namespace Csf.Render.Tests;

/// <summary>
/// A <see cref="DocIfBreak"/> that follows a named <see cref="DocGroup"/> takes that group's
/// branch, not its enclosing group's: a clause kept on its line has what follows beside it,
/// and a clause that broke has it below. The group's fit test reads the follower as flat and
/// measures it only up to its first line break.
/// </summary>
public sealed class DocRendererFollowsTests
{
    private readonly DocRenderer _renderer
        = new(
            indentWidth: 4,
            maxLineLength: 80);

    [Fact]
    public void A_Choice_From_A_Trial_Rolled_Back_Does_Not_Carry_Over()
    {
        // The preferred form breaks the clause and then fails on its last line; the fallback
        // walks the same clause again, which must judge its line afresh and break too.
        DocGroupId clause
            = new();

        Assert.Equal(
            $"{Text('p', 60)}\n    when c\n    => {Text('r', 15)}\ny",
            _renderer.Render(
                new DocFirstFit(
                    Preferred: new DocConcat(
                        [
                            new DocText(
                                Text(
                                    'p',
                                    78)),
                            Clause(clause),
                            Follower(
                                clause,
                                new DocText("r")),
                            new DocLine(LineMode.Hard),
                            new DocText(
                                Text(
                                    'x',
                                    90)),
                        ]),
                    Fallback: new DocConcat(
                        [
                            new DocText(
                                Text(
                                    'p',
                                    60)),
                            Clause(clause),
                            Follower(
                                clause,
                                new DocText(
                                    Text(
                                        'r',
                                        15))),
                            new DocLine(LineMode.Hard),
                            new DocText("y"),
                        ]))));
    }

    [Fact]
    public void A_Follower_Takes_The_Broken_Branch_Of_A_Group_That_Broke()
    {
        DocGroupId clause
            = new();

        Assert.Equal(
            $"{Text('p', 70)}\n    when c\n    => r",
            _renderer.Render(
                new DocConcat(
                    [
                        new DocText(
                            Text(
                                'p',
                                70)),
                        Clause(clause),
                        Follower(
                            clause,
                            new DocText("r")),
                    ])));
    }

    [Fact]
    public void A_Follower_Takes_The_Flat_Branch_Of_A_Group_That_Fits()
    {
        DocGroupId clause
            = new();

        Assert.Equal(
            "p when c => r",
            _renderer.Render(
                new DocConcat(
                    [
                        new DocText("p"),
                        Clause(clause),
                        Follower(
                            clause,
                            new DocText("r")),
                    ])));
    }

    [Fact]
    public void A_Group_Inside_A_Broken_Clause_Sees_Its_Line_End_Before_The_Follower()
    {
        // Read flat, the follower would put 70 more columns on the condition's line and
        // break it; below a clause that broke, it starts a line of its own.
        DocGroupId clause
            = new();

        DocGroup condition
            = new(
                new DocConcat(
                    [
                        new DocText("a"),
                        new DocLine(LineMode.SoftLine),
                        new DocText(
                            Text(
                                'b',
                                20)),
                    ]));

        Assert.Equal(
            $"{Text('p', 78)}\n    when a{Text('b', 20)}\n    => {Text('r', 70)}",
            _renderer.Render(
                new DocConcat(
                    [
                        new DocText(
                            Text(
                                'p',
                                78)),
                        Clause(
                            clause,
                            condition),
                        Follower(
                            clause,
                            new DocText(
                                Text(
                                    'r',
                                    70))),
                    ])));
    }

    [Fact]
    public void The_Group_Measures_Only_The_First_Line_Of_What_Follows()
    {
        // "p… when c => f(" fits: the clause stays, and the call breaks after it.
        DocGroupId clause
            = new();

        DocGroup call
            = new(
                new DocConcat(
                    [
                        new DocText("f("),
                        new DocIndent(
                            1,
                            new DocConcat(
                                [
                                    new DocLine(LineMode.SoftLine),
                                    new DocText(
                                        Text(
                                            'a',
                                            60)),
                                ])),
                        new DocText(")"),
                    ]));

        Assert.Equal(
            $"{Text('p', 60)} when c => f(\n    {Text('a', 60)})",
            _renderer.Render(
                new DocConcat(
                    [
                        new DocText(
                            Text(
                                'p',
                                60)),
                        Clause(clause),
                        Follower(
                            clause,
                            call),
                    ])));
    }

    private static string Text(
        char character,
        int count)
        => new(
            character,
            count);

    // ` when c` on the line while it fits, else `when c` on a line of its own one level in.
    private static DocGroup Clause(
        DocGroupId id,
        Doc? condition = null)
        => new(
            new DocIfBreak(
                WhenBroken: new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(LineMode.Hard),
                            new DocText("when "),
                            condition
                                ?? new DocText("c"),
                        ])),
                WhenFlat: new DocConcat(
                    [
                        new DocText(" when "),
                        condition
                            ?? new DocText("c"),
                    ])),
            Id: id);

    // ` => result` beside a clause kept on its line, `=> result` on a line of its own below
    // one that broke.
    private static DocIfBreak Follower(
        DocGroupId id,
        Doc result)
        => new(
            Follows: id,
            WhenBroken: new DocIndent(
                1,
                new DocConcat(
                    [
                        new DocLine(LineMode.Hard),
                        new DocText("=> "),
                        result,
                    ])),
            WhenFlat: new DocConcat(
                [
                    new DocText(" => "),
                    result,
                ]));
}
