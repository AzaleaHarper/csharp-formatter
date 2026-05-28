using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Fast-path for extracting the display text of a <see cref="SimpleNameSyntax"/>
/// at chain-chop and member-access render sites. The plain identifier case
/// (<see cref="IdentifierNameSyntax"/>) — the overwhelming majority — takes
/// <see cref="Microsoft.CodeAnalysis.SyntaxToken.Text"/>, which is the token's
/// pre-stored source-text string and allocates nothing. Other shapes
/// (<see cref="GenericNameSyntax"/>, etc.) fall back to the prior
/// <c>WithoutTrivia().NormalizeWhitespace().ToFullString().Trim()</c> pipeline
/// — those still need the subtree traversal to render type arguments.
/// </summary>
/// <remarks>
/// Why <see cref="Microsoft.CodeAnalysis.SyntaxToken.Text"/> and not
/// <c>ValueText</c>: identifiers escaped with <c>@</c> (e.g. <c>@class</c> as a
/// variable name) need the <c>@</c> preserved in the output for the source to
/// round-trip; <c>Text</c> keeps the verbatim source spelling, <c>ValueText</c>
/// strips the escape.
/// </remarks>
internal static class SimpleNameRendering
{
    public static string TextWithoutTrivia(
        SimpleNameSyntax simpleName)
        => simpleName is IdentifierNameSyntax identifierName
            ? identifierName
                .Identifier
                .Text
            : simpleName
                .WithoutTrivia()
                .NormalizeWhitespace()
                .ToFullString()
                .Trim();
}
