using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// The text of an identifier token as the source wrote it, for rendering a name.
/// </summary>
internal static class SyntaxTokenExtensions
{
    /// <summary>
    /// <see cref="SyntaxToken.Text"/>, never <see cref="SyntaxToken.ValueText"/>, for a name that
    /// is written out: the value text drops a verbatim <c>@</c> prefix and decodes a unicode
    /// escape, so a declaration rendered from it (<c>int class { get; set; }</c>) no longer
    /// parses. The value text is right for comparing a name with a symbol's.
    /// </summary>
    public static string IdentifierText(
        this SyntaxToken identifier)
        => identifier
            .Text;
}
