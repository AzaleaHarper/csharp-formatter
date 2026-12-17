using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an identifier name, keeping the author's text (a verbatim
/// <c>@class</c> included).
/// </summary>
internal static class IdentifierVisitor
{
    public static Doc Build(
        IdentifierNameSyntax identifier)
        => new DocText(
            identifier
                .Identifier
                .Text);
}
