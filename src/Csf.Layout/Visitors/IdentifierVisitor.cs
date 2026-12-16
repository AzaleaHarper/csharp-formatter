using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an identifier name expression: a single <c>name</c> reference,
/// optionally <c>@</c>-escaped or contextual (<c>var</c>, <c>nameof</c>). Spec § 4.2 —
/// identifiers reproduce the author's text exactly.
/// </summary>
/// <remarks>
/// Uses <see cref="IdentifierNameSyntax.Identifier"/>.<c>Text</c>
/// so the leading <c>@</c> on a verbatim identifier (<c>@class</c>) is preserved.
/// Generic names (<c>List&lt;int&gt;</c>) are <see cref="GenericNameSyntax"/>, a
/// distinct node that <see cref="ExpressionVisitor"/>'s fallback arm renders.
/// </remarks>
internal static class IdentifierVisitor
{
    public static Doc Build(
        IdentifierNameSyntax identifier)
        => new DocText(
            identifier
                .Identifier
                .Text);
}
