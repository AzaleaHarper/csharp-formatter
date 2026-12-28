using Microsoft.AspNetCore.Razor.Language.Syntax;

namespace Csf.Razor;

internal static class SyntaxTokenExtensions
{
    /// <summary>Whether the file does not hold this optional part of a tag.</summary>
    public static bool IsMissingOrNone(
        this SyntaxToken token)
        => token.Node is null
        || token.IsMissing
        || token
            .Content
            .Length
            == 0;
}
