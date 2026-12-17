using System.Text;

namespace Csf.Io;

/// <summary>Reads a source file, taking its encoding from its byte-order mark.</summary>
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

    // A collection expression bound to a ReadOnlySpan<byte> property is static data.
    private static ReadOnlySpan<byte> Utf8Bom
        => [
            0xEF,
            0xBB,
            0xBF
        ];

    private static ReadOnlySpan<byte> Utf16LeBom
        => [
            0xFF,
            0xFE
        ];

    private static ReadOnlySpan<byte> Utf16BeBom
        => [
            0xFE,
            0xFF
        ];

    private const int Utf16UnitBytes
        = 2;

    private const int SurrogatePairBytes
        = 2 * Utf16UnitBytes;

    internal static (SourceEncoding encoding, string text) Decode(
        byte[] bytes)
    {
        if (HasUtf8Bom(
            bytes))
        {
            return (
                SourceEncoding.Utf8Bom,
                DecodeStrictly(
                    bytes,
                    StrictUtf8,
                    "UTF-8",
                    Utf8Bom
                        .Length));
        }

        if (HasUtf16LeBom(
            bytes))
        {
            return (
                SourceEncoding.Utf16Le,
                DecodeStrictly(
                    bytes,
                    StrictUtf16Le,
                    "UTF-16",
                    Utf16LeBom
                        .Length));
        }

        if (HasUtf16BeBom(
            bytes))
        {
            return (
                SourceEncoding.Utf16Be,
                DecodeStrictly(
                    bytes,
                    StrictUtf16Be,
                    "UTF-16",
                    Utf16BeBom
                        .Length));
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
        => bytes
            .AsSpan()
            .StartsWith(
                Utf8Bom);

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
                        decoderFallbackException
                            .BytesUnknown
                            ?? []);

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
                ? bytes[offset] << 8
                    | bytes[offset + 1]
                : bytes[offset + 1] << 8
                    | bytes[offset]);

        while (offset + Utf16UnitBytes
            - 1
            < bytes
                .Length)
        {
            var unit
                = UnitAt(
                    offset);

            if (char
                .IsHighSurrogate(
                    unit)
                && offset + SurrogatePairBytes
                    - 1
                    < bytes
                        .Length
                && char
                    .IsLowSurrogate(
                        UnitAt(
                            offset + Utf16UnitBytes)))
            {
                offset
                    += SurrogatePairBytes;

                continue;
            }

            if (char
                .IsSurrogate(
                    unit))
            {
                return (
                    offset,
                    bytes[offset..(offset + Utf16UnitBytes)]);
            }

            offset
                += Utf16UnitBytes;
        }

        return offset < bytes.Length
            ? (
                offset,
                bytes[offset..])
            : null;
    }

    private static bool HasUtf16LeBom(
        byte[] bytes)
        => bytes
            .AsSpan()
            .StartsWith(
                Utf16LeBom);

    private static bool HasUtf16BeBom(
        byte[] bytes)
        => bytes
            .AsSpan()
            .StartsWith(
                Utf16BeBom);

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
