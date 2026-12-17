using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a pattern <c>is</c> (<c>x is { A: 1 }</c>, <c>x is not null</c>);
/// the pattern's own layout, the property-pattern chop included, comes from
/// <see cref="PatternVisitor"/>.
/// </summary>
internal static class IsPatternExpressionVisitor
{
    public static Doc Build(
        IsPatternExpressionSyntax isPattern)
        => Build(
            continuationIndent: 1,
            isPattern: isPattern);

    /// <param name="continuationIndent">
    /// The indent of the pattern's <c>and</c>/<c>or</c> lines, in levels from the line the
    /// expression starts on (<see cref="ExpressionVisitor.Build(ExpressionSyntax, int)"/>),
    /// wherever the tested expression's own lines end: as a chain's operator lines, they
    /// take the level of the position, not of the last link (spec § 3).
    /// </param>
    public static Doc Build(
        int continuationIndent,
        IsPatternExpressionSyntax isPattern)
    {
        // A chopping pattern leads with a hard line, so a trailing space after `is`
        // would dangle at the end of the previous line.
        var separator
            = HasChoppingPattern(
                isPattern.Pattern)
            ? " is"
            : " is ";

        return new DocConcat(
            [
                ExpressionVisitor.Build(
                    isPattern.Expression),
                new DocText(
                    separator),
                PatternVisitor.Build(
                    isPattern.Pattern,
                    continuationIndent),
            ]);
    }

    private static bool HasChoppingPattern(
        PatternSyntax pattern)
        // Only a recursive pattern with nothing before its `{`, or a list pattern with
        // elements, leads with a hard line; a type or a positional list (`is Foo { … }`,
        // `is (a, b) { … }`) renders first and needs the space, or the output reads `isFoo`.
        => pattern is RecursivePatternSyntax
        {
            Type: null,
            PositionalPatternClause: null,
            PropertyPatternClause.Subpatterns.Count: > 0,
        }
            or ListPatternSyntax
            {
                Patterns.Count: > 0,
            };
}
