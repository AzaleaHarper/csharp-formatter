using System.Linq;
using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// A stable, cross-compilation string identity for a signature-family root. Two
/// <see cref="ISymbol"/>s from different <see cref="Microsoft.CodeAnalysis.Compilation"/>s
/// cannot be compared by reference or <see cref="SymbolEqualityComparer"/>; the
/// per-(project, TFM) intersection rule keys families on this string instead.
/// </summary>
internal static class FamilyKey
{
    /// <summary>
    /// The documentation-comment ID of <paramref name="symbol"/>'s original
    /// definition — identical for the same logical member across compilations.
    /// Local functions have no doc ID; they fall back to a source-location key,
    /// which is stable across TFM parses of the same file text.
    /// </summary>
    public static string Of(
        ISymbol symbol)
    {
        var iSymbol
            = symbol
                .OriginalDefinition;

        var documentationCommentId
            = iSymbol
                .GetDocumentationCommentId();

        if (!string.IsNullOrEmpty(
            documentationCommentId))
        {
            return documentationCommentId;
        }

        var location
            = iSymbol
                .Locations
                .FirstOrDefault(
                    location =>
                    location
                        .IsInSource);

        return location is not null
            ? $"{location
                .SourceTree?.FilePath}#{location
                .SourceSpan}"
            : iSymbol
                .ToDisplayString();
    }
}
