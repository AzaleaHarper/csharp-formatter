using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for the <c>base</c> expression.
/// </summary>
internal static class BaseExpressionVisitor
{
    public static Doc Build(
        BaseExpressionSyntax @base)
        => new DocText(
            @base
                .Token
                .Text);
}
