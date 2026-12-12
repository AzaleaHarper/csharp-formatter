using System.Text;

namespace Csf.Io;

/// <summary>
/// Writes formatted text back to disk using the canonical encoding for the file extension
/// (per spec § 4.1). LF line endings; final newline guaranteed.
/// </summary>
public static class SourceFileWriter
{
    internal static byte[] EncodeForExtension(
        string path,
        string text)
        => Encode(
            SourceEncodingPolicy
                .CanonicalForExtension(
                    Path
                        .GetExtension(
                            path)),
            NormalizeNewlines(
                text));

    // Encodes text AS-IS under one SourceEncoding — no newline normalization, no final-
    // newline guarantee. The single place that maps a SourceEncoding to bytes (+ its BOM
    // preamble), shared by the normalize-then-encode default path (EncodeForExtension) and
    // the write-verbatim override path (WriteFinalizedAsync).
    private static byte[] Encode(
        SourceEncoding sourceEncoding,
        string text)
        => sourceEncoding switch
        {
            SourceEncoding.Utf16Be =>
                PrependBytes(
                    Encoding
                        .BigEndianUnicode
                        .GetBytes(
                            text),
                    Encoding
                        .BigEndianUnicode
                        .GetPreamble()),
            SourceEncoding.Utf16Le =>
                PrependBytes(
                    Encoding
                        .Unicode
                        .GetBytes(
                            text),
                    Encoding
                        .Unicode
                        .GetPreamble()),
            SourceEncoding.Utf8Bom =>
                PrependBytes(
                    Encoding
                        .UTF8
                        .GetBytes(
                            text),
                    new byte[]
                    {
                        0xEF,
                        0xBB,
                        0xBF,
                    }),
            SourceEncoding.Utf8NoBom =>
                Encoding
                    .UTF8
                    .GetBytes(
                        text),
            _ =>
                throw new InvalidOperationException(
                    $"Unsupported encoding: {sourceEncoding}"),
        };

    private static string NormalizeNewlines(
        string text)
    {
        var lf
            = text
                .Replace(
                    "\r\n",
                    "\n")
                .Replace(
                    "\r",
                    "\n");

        if (!lf
            .EndsWith(
                '\n'))
        {
            lf
                += "\n";
        }

        return lf;
    }

    internal static byte[] PrependBytes(
        byte[] body,
        byte[] prefix)
    {
        if (prefix.Length == 0)
        {
            return body;
        }

        var result
            = new byte[prefix.Length + body.Length];

        Buffer
            .BlockCopy(
                prefix,
                0,
                result,
                0,
                prefix.Length);

        Buffer
            .BlockCopy(
                body,
                0,
                result,
                prefix.Length,
                body.Length);

        return result;
    }

    public static void Write(
        string path,
        string text)
    {
        var bytes
            = EncodeForExtension(
                path,
                text);

        File
            .WriteAllBytes(
                path,
                bytes);
    }

    public static async Task WriteAsync(
        string path,
        string text,
        CancellationToken cancellationToken = default)
    {
        var bytes
            = EncodeForExtension(
                path,
                text);

        await File
            .WriteAllBytesAsync(
                path,
                bytes,
                cancellationToken);
    }

    /// <summary>
    /// Writes already-finalized text VERBATIM — no newline normalization and no
    /// guaranteed final newline — so the caller's resolved <c>end_of_line</c> /
    /// <c>insert_final_newline</c> (a CRLF or no-trailing-newline form computed
    /// upstream) survives to disk untouched. Encoding: a UTF-8 BOM is forced when
    /// <paramref name="utf8Bom"/> (the <c>charset = utf-8-bom</c> override); otherwise
    /// the canonical encoding for the extension is kept — so a <c>.cs</c>/<c>.csx</c>
    /// file (canonically utf-8-bom) does NOT silently lose its BOM merely because an
    /// unrelated whitespace key routed it here. Contrast <see cref="WriteAsync"/>, which
    /// re-normalizes to LF + final newline and is the unchanged default path.
    /// </summary>
    public static async Task WriteFinalizedAsync(
        string finalizedText,
        string path,
        bool utf8Bom,
        CancellationToken cancellationToken = default)
    {
        var sourceEncoding
            = utf8Bom
                ? SourceEncoding.Utf8Bom
                : SourceEncodingPolicy
                    .CanonicalForExtension(
                        Path
                            .GetExtension(
                                path));

        await File
            .WriteAllBytesAsync(
                path,
                Encode(
                    sourceEncoding,
                    finalizedText),
                cancellationToken);
    }
}
