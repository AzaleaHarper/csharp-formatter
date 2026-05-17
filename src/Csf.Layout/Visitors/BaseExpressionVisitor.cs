using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the <c>base</c> expression. Spec § 4.2 — keyword is rendered
/// verbatim.
/// </summary>
/// <remarks>Plan 2 / Task 15.</remarks>
internal static class BaseExpressionVisitor
{
    public static Doc Build(
        BaseExpressionSyntax @base)
        => new DocText(
            @base
                .Token
                .Text);
}
