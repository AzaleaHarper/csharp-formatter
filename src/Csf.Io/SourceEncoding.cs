namespace Csf.Io;

/// <summary>The encodings csf reads and writes.</summary>
public enum SourceEncoding
{
    Utf8NoBom,
    Utf8Bom,
    Utf16Le,
    Utf16Be,
}

/// <summary>
/// The encoding csf writes a file in, by extension: UTF-8 with a byte-order mark for C#
/// and project files (spec § 1 for <c>.cs</c> and <c>.csx</c>), plain UTF-8 otherwise.
/// </summary>
public static class SourceEncodingPolicy
{
    private static readonly HashSet<string> BomExtensions
        = new(StringComparer.OrdinalIgnoreCase)
        {
            ".cs",
            ".csx",
            ".razor",
            ".resx",
            ".csproj",
            ".proj",
            ".props",
            ".slnx",
            ".sqlproj",
            ".targets",
            ".vbproj",
            """.cshtml""",
        };

    public static SourceEncoding CanonicalForExtension(
        string extension)
        => BomExtensions.Contains(extension)
        ? SourceEncoding.Utf8Bom
        : SourceEncoding.Utf8NoBom;

    /// <summary>
    /// Whether <paramref name="text"/> starts with a <c>#!</c> line, which the system reads to
    /// run the file itself. It is not found behind a byte-order mark, so such a file never
    /// gets one.
    /// </summary>
    public static bool RunsByItself(
        string text)
        => text.StartsWith(
            "#!",
            StringComparison.Ordinal);
}
