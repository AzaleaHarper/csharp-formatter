using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The <c>when</c> clause of a switch-expression arm or a <c>case</c> label (spec § 3): a
/// condition that is an atom, or two atoms joined by one operator the chain rule keeps whole
/// (<c>when i > 0</c>), stays on the pattern's line; any other starts the next line one level
/// in and breaks from there, and what follows the clause (<c>=&gt; result</c>, <c>:</c>) then
/// starts a line of its own at that indent.
/// </summary>
internal static class WhenClauseDoc
{
    /// <summary>
    /// The clause on a line of its own one level in, then <paramref name="tail"/>, which
    /// starts its own line when it is a result's <c>=&gt;</c> and follows the condition when
    /// it is a label's <c>:</c>.
    /// </summary>
    public static Doc OnItsOwnLine(
        WhenClauseSyntax whenClause,
        Doc tail)
        => new DocIndent(
            1,
            new DocConcat(
                [
                    DocLine.Hard,
                    CommentVisitor
                        .BuildLeading(
                            whenClause
                                .WhenKeyword),
                    new DocText(
                        "when "),
                    ExpressionVisitor
                        .Build(
                            whenClause
                                .Condition),
                    tail,
                ]));

    /// <summary>The clause after the pattern, on the pattern's line.</summary>
    public static Doc OnThePatternLine(
        WhenClauseSyntax whenClause)
        => new DocConcat(
            [
                new DocText(
                    " when "),
                Atoms
                    .IsAtom(
                        whenClause
                            .Condition)
                    ? Atoms
                        .Text(
                            whenClause
                                .Condition)
                    : ExpressionVisitor
                        .Build(
                            whenClause
                                .Condition),
            ]);

    public static bool StaysOnThePatternLine(
        WhenClauseSyntax whenClause)
        => Atoms
            .IsAtom(
                whenClause
                    .Condition)
            || IsPairOfAtoms(
                whenClause
                    .Condition);

    // A deeper binary (`a < b.Days(1)`) on the pattern line would break inside an operand
    // where the pattern leaves it no room of its own; a pair reads as one condition.
    private static bool IsPairOfAtoms(
        ExpressionSyntax condition)
        => condition is BinaryExpressionSyntax binary
            && !ExpressionWrapping
                .Breaks(
                    binary)
            && Atoms
                .IsAtom(
                    binary
                        .Left)
            && Atoms
                .IsAtom(
                    binary
                        .Right);
}
