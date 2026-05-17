using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the <c>this</c> expression. Spec § 4.2 — keyword is rendered
/// verbatim.
/// </summary>
/// <remarks>Plan 2 / Task 15.</remarks>
internal static class ThisExpressionVisitor
{
    public static Doc Build(
        ThisExpressionSyntax @this)
        => new DocText(
            @this
                .Token
                .Text);
}
