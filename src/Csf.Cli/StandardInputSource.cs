using System.Text;

namespace Csf.Cli;

/// <summary>
/// The text on csf's standard input, for <c>--stdin</c>: read to its end and decoded as
/// UTF-8, strictly, as <see cref="Csf.Io.SourceFileReader"/> decodes a file. A byte order
/// mark is dropped; the text is what is formatted, and the encoding is the file's business
/// when it is written.
/// </summary>
internal static class StandardInputSource
{
    private static readonly UTF8Encoding StrictUtf8
        = new(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true);

    private static ReadOnlySpan<byte> Utf8Bom
        => [
            0xEF,
            0xBB,
            0xBF
        ];

    /// <summary>
    /// All of standard input as text. Throws <see cref="DecoderFallbackException"/> when the
    /// bytes are not UTF-8.
    /// </summary>
    public static async Task<string> ReadAsync()
    {
        await using var standardInput
            = Console.OpenStandardInput();

        using MemoryStream buffer
            = new();

        await standardInput
            .CopyToAsync(
                buffer);

        var bytes
            = buffer
                .GetBuffer()
                .AsMemory(
                    0,
                    (int)buffer
                        .Length);

        if (bytes
            .Span
            .StartsWith(
                Utf8Bom))
        {
            bytes
                = bytes[Utf8Bom.Length..];
        }

        return StrictUtf8
            .GetString(
                bytes
                    .Span);
    }
}
