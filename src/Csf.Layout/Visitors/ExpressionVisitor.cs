using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Top-level dispatcher for any <see cref="ExpressionSyntax"/>. Pattern-matches on the
/// concrete expression kind and delegates to the matching kind-specific visitor; falls
/// back to <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> for kinds that have
/// no dedicated visitor yet.
/// </summary>
/// <remarks>
/// Plan 2 / Task 15 introduces this dispatcher with eight initial arms (the atomic and
/// access expressions). Tasks 16/17/18/19 add arms for binary, invocation, lambda, and
/// initializer expressions respectively. Until then the fallback arm preserves
/// behavior — every expression still renders, just without any kind-specific layout.
///
/// The dispatcher is opt-in: existing callers that read full-expression text via
/// <c>NormalizeWhitespace</c> directly are unchanged. Migration to <c>ExpressionVisitor.Build</c>
/// happens piecemeal as later tasks need the kind-specific layout (e.g. Task 17 will
/// switch invocation-bearing call sites so chain-chop fires).
/// </remarks>
internal static class ExpressionVisitor
{
    public static Doc Build(ExpressionSyntax expression) => expression switch
    {
        BaseExpressionSyntax @base => BaseExpressionVisitor.Build(@base),
        ConditionalAccessExpressionSyntax conditionalAccess => ConditionalAccessVisitor.Build(conditionalAccess),
        ElementAccessExpressionSyntax elementAccess => ElementAccessVisitor.Build(elementAccess),
        IdentifierNameSyntax identifier => IdentifierVisitor.Build(identifier),
        LiteralExpressionSyntax literal => LiteralVisitor.Build(literal),
        MemberAccessExpressionSyntax memberAccess => MemberAccessVisitor.Build(memberAccess),
        ParenthesizedExpressionSyntax parenthesized => ParenthesizedExpressionVisitor.Build(parenthesized),
        ThisExpressionSyntax @this => ThisExpressionVisitor.Build(@this),
        _ => new DocText(expression.NormalizeWhitespace().ToFullString().Trim()),
    };
}
