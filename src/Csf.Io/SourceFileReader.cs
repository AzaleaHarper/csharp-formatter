using System.Text;

namespace Csf.Io;

/// <summary>
/// Reads a file from disk, detects its encoding via BOM sniff, and returns the decoded
/// text along with the discovered <see cref="SourceEncoding"/>.
/// </summary>
/// <remarks>
/// Decoding is strict. A byte sequence that is not valid in the file's encoding throws
/// <see cref="SourceEncodingException"/> instead of becoming U+FFFD: csf writes back the
/// text it read, so a lenient decode would replace the file's own bytes for good. An
/// encoded U+FFFD is valid and reads as itself.
/// </remarks>
public static class SourceFileReader
{
    private static readonly UnicodeEncoding StrictUtf16Be
        = new(
            bigEndian: true,
            byteOrderMark: false,
            throwOnInvalidBytes: true);

    private static readonly UnicodeEncoding StrictUtf16Le
        = new(
            bigEndian: false,
            byteOrderMark: false,
            throwOnInvalidBytes: true);

    private static readonly UTF8Encoding StrictUtf8
        = new(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true);

    internal static (SourceEncoding encoding, string text) Decode(
        byte[] bytes)
    {
        if (HasUtf8Bom(bytes))
        {
            return (
                SourceEncoding.Utf8Bom,
                DecodeStrictly(
                    bytes,
                    StrictUtf8,
                    "UTF-8",
                    3));
        }

        if (HasUtf16LeBom(bytes))
        {
            return (
                SourceEncoding.Utf16Le,
                DecodeStrictly(
                    bytes,
                    StrictUtf16Le,
                    "UTF-16",
                    2));
        }

        if (HasUtf16BeBom(bytes))
        {
            return (
                SourceEncoding.Utf16Be,
                DecodeStrictly(
                    bytes,
                    StrictUtf16Be,
                    "UTF-16",
                    2));
        }

        return (
            SourceEncoding.Utf8NoBom,
            DecodeStrictly(
                bytes,
                StrictUtf8,
                "UTF-8",
                0));
    }

    private static bool HasUtf8Bom(
        byte[] bytes)
        => bytes.Length >= 3
            && bytes[0] == 0xEF
            && bytes[1] == 0xBB
            && bytes[2] == 0xBF;

    // Decodes the bytes after the byte-order mark, or names the first invalid byte
    // sequence by its offset in the file.
    private static string DecodeStrictly(
        byte[] bytes,
        Encoding encoding,
        string encodingName,
        int start)
    {
        try
        {
            return encoding
                .GetString(
                    bytes,
                    start,
                    bytes.Length - start);
        }
        catch (DecoderFallbackException decoderFallbackException)
        {
            var (
                offset,
                invalidBytes)
                = (encoding is UnicodeEncoding
                    ? FirstUnpairedUtf16Unit(
                        ReferenceEquals(
                            encoding,
                            StrictUtf16Be),
                        bytes,
                        start)
                    : null)
                    ?? (
                        start + decoderFallbackException.Index,
                        decoderFallbackException.BytesUnknown ?? []);

            throw new SourceEncodingException(
                decoderFallbackException,
                $"not valid {encodingName} ({Convert.ToHexString(invalidBytes)} at offset {offset})");
        }
    }

    // The first UTF-16 code unit after the byte-order mark that is not half of a surrogate
    // pair, or an odd last byte, with its offset in the file. Found here because
    // UnicodeEncoding reports a lone high surrogate at the unit after it.
    private static (int Offset, byte[] Bytes)? FirstUnpairedUtf16Unit(
        bool bigEndian,
        byte[] bytes,
        int start)
    {
        var offset
            = start;

        char UnitAt(
            int offset)
            => (char)(bigEndian
                ? bytes[offset] << 8 | bytes[offset + 1]
                : bytes[offset + 1] << 8 | bytes[offset]);

        while (offset + 1 < bytes.Length)
        {
            var unit
                = UnitAt(
                    offset);

            if (char
                    .IsHighSurrogate(
                        unit)
                && offset + 3
                    < bytes
                        .Length
                && char
                    .IsLowSurrogate(
                        UnitAt(
                            offset + 2)))
            {
                offset
                    += 4;

                continue;
            }

            if (char.IsSurrogate(unit))
            {
                return (
                    offset,
                    bytes[offset..(offset + 2)]);
            }

            offset
                += 2;
        }

        return offset < bytes.Length
            ? (
                offset,
                bytes[offset..])
            : null;
    }

    private static bool HasUtf16LeBom(
        byte[] bytes)
        => bytes.Length >= 2
            && bytes[0] == 0xFF
            && bytes[1] == 0xFE;

    private static bool HasUtf16BeBom(
        byte[] bytes)
        => bytes.Length >= 2
            && bytes[0] == 0xFE
            && bytes[1] == 0xFF;

    public static SourceFile Read(
        string path)
    {
        var bytes
            = File
                .ReadAllBytes(
                    path);

        var (
            encoding,
            text)
            = Decode(
                bytes);

        return new SourceFile(
            path,
            encoding,
            text);
    }

    public static async Task<SourceFile> ReadAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var bytes
            = await File
                .ReadAllBytesAsync(
                    path,
                    cancellationToken);

        var (
            encoding,
            text)
            = Decode(
                bytes);

        return new SourceFile(
            path,
            encoding,
            text);
    }
}
