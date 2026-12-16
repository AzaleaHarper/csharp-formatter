using Microsoft.CodeAnalysis;

namespace Csf.Layout.Visitors;

/// <summary>
/// The text of an identifier token as the source wrote it, for rendering a name.
/// </summary>
internal static class SyntaxTokenExtensions
{
    /// <summary>
    /// <see cref="SyntaxToken.Text"/>, never <see cref="SyntaxToken.ValueText"/>, for a name that
    /// is written out: the value text drops a verbatim prefix and decodes a unicode escape, and
    /// a declaration rendered from it (<c>public int class { get; set; }</c> for a property
    /// named <c>@class</c>) no longer parses, so the round-trip check refused the file (audit
    /// RF1, 2026-12-13). The value text stays right for comparing a name with a symbol's.
    /// </summary>
    public static string IdentifierText(
        this SyntaxToken identifier)
        => identifier
            .Text;
}
