using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Reads the token's <c>Text</c> rather than <c>ValueText</c> so escape sequences and
/// numeric prefixes stay exactly as the author wrote them.
/// </summary>
internal static class LiteralVisitor
{
    public static Doc Build(
        LiteralExpressionSyntax literal)
        => new DocText(
            literal
                .Token
                .Text);
}
