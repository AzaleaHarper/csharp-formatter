using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The <c>when</c> clause of a switch-expression arm or a <c>case</c> label (spec § 3): a
/// condition that is an atom or a pair (<c>when ready</c>, <c>when i > 0</c>) stays on the
/// pattern's line while that line fits in 80 columns; any other, and one whose line would
/// pass the width, starts the next line one level in and breaks from there, and what follows
/// the clause (<c>=&gt; result</c>, <c>:</c>) then starts a line of its own at that indent.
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
                    CommentVisitor.BuildLeading(whenClause.WhenKeyword),
                    new DocText("when "),
                    ExpressionVisitor.Build(whenClause.Condition),
                    tail,
                ]));

    /// <summary>
    /// The clause on the pattern's line, then <paramref name="besideIt"/>, while that line,
    /// what follows included, fits in the width; past it the clause on a line of its own as
    /// any other condition's (<see cref="OnItsOwnLine"/>), then <paramref name="belowIt"/>
    /// one level in. Only the first line of what follows counts: a result that breaks lower
    /// down leaves the clause where it is.
    /// </summary>
    public static Doc OnThePatternLineWhileItFits(
        WhenClauseSyntax whenClause,
        Doc besideIt,
        Doc belowIt)
    {
        if (!AtomJoin.WidthJudges(whenClause))
        {
            return new DocConcat(
                [
                    OnThePatternLine(whenClause),
                    besideIt,
                ]);
        }

        DocGroupId clause
            = new();

        return new DocConcat(
            [
                new DocGroup(
                    new DocIfBreak(
                        WhenBroken: OnItsOwnLine(
                            whenClause,
                            DocEmpty.Instance),
                        WhenFlat: OnThePatternLine(whenClause)),
                    Id: clause,
                    IsAtomJoin: true),
                new DocIfBreak(
                    Follows: clause,
                    WhenBroken: new DocIndent(
                        1,
                        belowIt),
                    WhenFlat: besideIt),
            ]);
    }

    // The clause after the pattern, on the pattern's line.
    private static DocConcat OnThePatternLine(
        WhenClauseSyntax whenClause)
        => new DocConcat(
            [
                new DocText(" when "),
                Atoms.IsAtom(whenClause.Condition)
                    ? Atoms.Text(whenClause.Condition)
                    : ExpressionVisitor.Build(whenClause.Condition),
            ]);

    // A deeper binary (`a < b.Days(1)`) on the pattern line would break inside an operand
    // where the pattern leaves it no room of its own; a pair reads as one condition.
    public static bool StaysOnThePatternLine(
        WhenClauseSyntax whenClause)
        => Pairs.IsWrittenWhole(whenClause.Condition);
}
