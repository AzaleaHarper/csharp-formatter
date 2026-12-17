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
            firstLineIndent: 0,
            isPattern: isPattern);

    /// <summary>
    /// Builds the expression with <paramref name="firstLineIndent"/>, the indent in levels
    /// relative to its base of the line it starts on: 0 normally, -1 inside an
    /// <c>if</c>/<c>while</c> condition, whose parentheses indent everything after the
    /// keyword's line. An <c>and</c>/<c>or</c> continuation goes one level deeper than
    /// the line the pattern starts on.
    /// </summary>
    public static Doc Build(
        int firstLineIndent,
        IsPatternExpressionSyntax isPattern)
    {
        // A chopping pattern leads with a hard line, so a trailing space after `is`
        // would dangle at the end of the previous line.
        var separator
            = HasChoppingPattern(
                isPattern
                    .Pattern)
                ? " is"
                : " is ";

        var expressionDoc
            = ExpressionVisitor
                .Build(
                    isPattern
                        .Expression);

        return new DocConcat(
            [
                expressionDoc,
                new DocText(
                    separator),
                PatternVisitor
                    .Build(
                        isPattern
                            .Pattern,
                        DocShape
                            .LastLineIndent(
                                expressionDoc)
                            ?? firstLineIndent),
            ]);
    }

    private static bool HasChoppingPattern(
        PatternSyntax pattern)
        // Only an untyped recursive pattern leads with a hard line; a typed one
        // (`is Foo { … }`) renders the type first and needs the space, or the output
        // reads `isFoo`.
        => pattern is RecursivePatternSyntax
        {
            Type: null,
            PropertyPatternClause.Subpatterns.Count: > 0,
        };
}
