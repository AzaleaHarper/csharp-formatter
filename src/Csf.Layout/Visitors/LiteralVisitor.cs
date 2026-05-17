using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a literal expression: numeric (<c>42</c>, <c>3.14</c>), string
/// (<c>"hi"</c>), boolean (<c>true</c> / <c>false</c>), <c>null</c>, <c>default</c>,
/// character. Spec § 4.2 — literals reproduce the author's text byte-for-byte (no
/// rewriting of <c>0xFF</c> → decimal, <c>"A"</c> → <c>"A"</c>, etc.).
/// </summary>
/// <remarks>
/// Plan 2 / Task 15. Reads <see cref="LiteralExpressionSyntax.Token"/>'s
/// <c>Text</c> rather than <c>ValueText</c> so escape sequences and numeric prefixes
/// stay exactly as the author wrote them.
/// </remarks>
internal static class LiteralVisitor
{
    public static Doc Build(
        LiteralExpressionSyntax literal)
        => new DocText(
            literal
                .Token
                .Text);
}
