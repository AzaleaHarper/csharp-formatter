using System.Text;

namespace Csf.Io;

/// <summary>
/// Writes formatted text to disk in the canonical encoding for the extension (spec § 1),
/// with LF line endings and one final newline; <see cref="WriteFinalizedAsync"/> writes
/// text as it is.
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
    /// Writes <paramref name="finalizedText"/> as it is, with no newline normalization and
    /// no final newline added, so the <c>end_of_line</c> and <c>insert_final_newline</c> the
    /// caller resolved reach the disk. <paramref name="utf8Bom"/> forces a UTF-8 byte-order
    /// mark (<c>charset = utf-8-bom</c>); otherwise the extension's canonical encoding is
    /// kept, so a <c>.cs</c> file routed here by a whitespace key keeps its mark.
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

    // The one place a SourceEncoding becomes bytes and a preamble; touches no newline.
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
}
