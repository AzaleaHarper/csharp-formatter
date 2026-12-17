using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

internal static class BaseExpressionVisitor
{
    public static Doc Build(
        BaseExpressionSyntax @base)
        => new DocText(
            @base
                .Token
                .Text);
}
