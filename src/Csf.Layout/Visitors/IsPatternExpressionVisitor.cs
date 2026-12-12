using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an <see cref="IsPatternExpressionSyntax"/> — the
/// pattern-bearing <c>is</c> form: <c>request is { Body.IsValid: true }</c>,
/// <c>x is not null</c>, <c>n is &gt; 0 and &lt; 10</c>. Spec § 4.3 — chop_always
/// when the pattern is a recursive pattern with ≥ 1 sub-property; everything
/// else stays inline.
/// </summary>
/// <remarks>
/// Plan 2 / Task 18. The legacy non-pattern <c>is</c> form (<c>request is Foo</c>)
/// and the <c>as</c> operator are <see cref="BinaryExpressionSyntax"/> nodes
/// handled by <see cref="BinaryExpressionVisitor"/>; this visitor is strictly for
/// the C# 8+ pattern-bearing form. Pattern layout is delegated to
/// <see cref="PatternVisitor"/> — its chop decisions flow through unchanged so
/// the spec § 4.3 recursive-pattern shape (`is\n    {\n        …\n    }`)
/// renders correctly here.
/// </remarks>
internal static class IsPatternExpressionVisitor
{
    public static Doc Build(
        IsPatternExpressionSyntax isPattern)
        => Build(firstLineIndent: 0, isPattern: isPattern);

    /// <summary>
    /// <paramref name="firstLineIndent"/>: the indent, in levels relative to this
    /// expression's base, of the line it starts on — 0 normally; -1 inside an
    /// <c>if</c>/<c>while</c> condition, whose parentheses indent everything after the
    /// keyword's line. The pattern starts on that line, or on the line the tested
    /// expression ends on when that one chops; an <c>and</c>/<c>or</c> continuation
    /// goes one level deeper than it (see <see cref="PatternVisitor.Build(PatternSyntax, int)"/>).
    /// </summary>
    public static Doc Build(
        int firstLineIndent,
        IsPatternExpressionSyntax isPattern)
    {
        // When the pattern chops (recursive pattern with sub-properties), it
        // leads with a hard line — so a trailing space after `is` would dangle
        // on the previous line. Drop the space in that case; let the pattern's
        // hard line provide separation. For inline patterns (constant, type,
        // unary `not null`, relational, etc.) the trailing space separates
        // `is` from the pattern text on the same line.
        var separator
            = HasChoppingPattern(
                isPattern.Pattern)
                ? " is"
                : " is ";

        var expressionDoc
            = ExpressionVisitor
                .Build(
                    isPattern.Expression);

        return new DocConcat(
            [
                expressionDoc,
                new DocText(
                    separator),
                PatternVisitor
                    .Build(
                        isPattern.Pattern,
                        DocShape
                            .LastLineIndent(
                                expressionDoc)
                            ?? firstLineIndent),
            ]);
    }

    private static bool HasChoppingPattern(
        PatternSyntax pattern)
        // Only an UNTYPED recursive pattern (`{ … }` with no leading type) chops with a
        // leading hard line — there the trailing space after `is` would dangle. A typed
        // recursive pattern (`is Foo { … }`) renders the type name first, so `is` keeps
        // its trailing space or the output collapses to `isFoo`.
        => pattern is RecursivePatternSyntax
        {
            Type: null,
            PropertyPatternClause.Subpatterns.Count: > 0,
        };
}
