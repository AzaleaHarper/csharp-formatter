using System.Text;

namespace Csf.Io;

/// <summary>
/// Reads a file from disk, detects its encoding via BOM sniff, and returns the decoded
/// text along with the discovered <see cref="SourceEncoding"/>.
/// </summary>
public static class SourceFileReader
{
    internal static (SourceEncoding encoding, string text) Decode(
        byte[] bytes)
    {
        if (HasUtf8Bom(bytes))
        {
            return (
                SourceEncoding.Utf8Bom,
                Encoding
                    .UTF8
                    .GetString(
                        bytes,
                        3,
                        bytes.Length - 3));
        }

        if (HasUtf16LeBom(bytes))
        {
            return (
                SourceEncoding.Utf16Le,
                Encoding
                    .Unicode
                    .GetString(
                        bytes,
                        2,
                        bytes.Length - 2));
        }

        if (HasUtf16BeBom(bytes))
        {
            return (
                SourceEncoding.Utf16Be,
                Encoding
                    .BigEndianUnicode
                    .GetString(
                        bytes,
                        2,
                        bytes.Length - 2));
        }

        return (
            SourceEncoding.Utf8NoBom,
            Encoding
                .UTF8
                .GetString(
                    bytes));
    }

    private static bool HasUtf8Bom(
        byte[] bytes)
        => bytes.Length >= 3
            && bytes[0] == 0xEF
            && bytes[1] == 0xBB
            && bytes[2] == 0xBF;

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
