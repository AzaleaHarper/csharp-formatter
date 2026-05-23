namespace Csf.Io;

/// <summary>
/// The narrow set of encodings the formatter recognizes. Unsupported encodings cause
/// a per-file error (per spec § 8 — "skip; log; exit 2").
/// </summary>
public enum SourceEncoding
{
    Utf8NoBom,
    Utf8Bom,
    Utf16Le,
    Utf16Be,
}

/// <summary>
/// Resolves the canonical output encoding for a file extension.
/// Per spec § 4.1: utf-8-bom for `.cs`, `.csx`, `.razor`, `.resx`, `.csproj`, `.props`,
/// `.targets`, `.cshtml`. Plain utf-8 for everything else.
/// </summary>
public static class SourceEncodingPolicy
{
    private static readonly HashSet<string> BomExtensions
        = new(
            StringComparer.OrdinalIgnoreCase)
        {
            ".cs",
            ".csx",
            ".razor",
            ".resx",
            ".csproj",
            ".props",
            ".targets",
            """.cshtml""",
        };

    public static SourceEncoding CanonicalForExtension(
        string extension)
        => BomExtensions
            .Contains(
                extension)
            ? SourceEncoding.Utf8Bom
            : SourceEncoding.Utf8NoBom;
}
