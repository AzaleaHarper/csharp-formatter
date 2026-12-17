using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

internal static class ThisExpressionVisitor
{
    public static Doc Build(
        ThisExpressionSyntax @this)
        => new DocText(
            @this
                .Token
                .Text);
}
