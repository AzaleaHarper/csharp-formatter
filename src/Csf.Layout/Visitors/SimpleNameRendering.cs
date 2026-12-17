using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Renders the text of a <see cref="SimpleNameSyntax"/>. A plain identifier, the common
/// case, takes the token's <c>Text</c>, which allocates nothing; a generic name needs the
/// subtree walk of <see cref="NormalizedText"/> to render its type arguments.
/// </summary>
/// <remarks>
/// <c>Text</c> rather than <c>ValueText</c> so an <c>@</c> escape (<c>@class</c>) survives.
/// </remarks>
internal static class SimpleNameRendering
{
    public static string TextWithoutTrivia(
        SimpleNameSyntax simpleName)
        => simpleName is IdentifierNameSyntax identifierName
            ? identifierName
                .Identifier
                .Text
            : NormalizedText
                .FlatText(
                    simpleName);
}
