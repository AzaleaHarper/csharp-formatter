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
    {
        var normalized
            = NormalizeNewlines(
                text);

        var sourceEncoding
            = SourceEncodingPolicy.CanonicalForExtension(
                Path.GetExtension(
                    path));

        return sourceEncoding switch
        {
            SourceEncoding.Utf16Be => PrependBytes(
                Encoding
                    .BigEndianUnicode
                    .GetPreamble(),
                Encoding
                    .BigEndianUnicode
                    .GetBytes(
                        normalized)),
            SourceEncoding.Utf16Le => PrependBytes(
                Encoding
                    .Unicode
                    .GetPreamble(),
                Encoding
                    .Unicode
                    .GetBytes(
                        normalized)),
            SourceEncoding.Utf8Bom => PrependBytes(
                new byte[]
                {
                    0xEF,
                    0xBB,
                    0xBF,
                },
                Encoding
                    .UTF8
                    .GetBytes(
                        normalized)),
            SourceEncoding.Utf8NoBom =>
                Encoding
                    .UTF8
                    .GetBytes(
                        normalized),
            _ => throw new InvalidOperationException($"Unsupported encoding: {sourceEncoding}"),
        };
    }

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
        byte[] prefix,
        byte[] body)
    {
        if (prefix.Length == 0)
        {
            return body;
        }

        var result
            = new byte[prefix.Length + body.Length];

        Buffer.BlockCopy(
            prefix,
            0,
            result,
            0,
            prefix
                .Length);

        Buffer.BlockCopy(
            body,
            0,
            result,
            prefix
                .Length,
            body
                .Length);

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

        File.WriteAllBytes(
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

        await File.WriteAllBytesAsync(
            path,
            bytes,
            cancellationToken);
    }
}
