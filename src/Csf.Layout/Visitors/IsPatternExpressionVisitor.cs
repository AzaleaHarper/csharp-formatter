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
    public static Doc Build(IsPatternExpressionSyntax isPattern)
        => new DocConcat(
            [
                ExpressionVisitor.Build(isPattern.Expression),
                new DocText(" is "),
                PatternVisitor.Build(isPattern.Pattern),
            ]);
}
