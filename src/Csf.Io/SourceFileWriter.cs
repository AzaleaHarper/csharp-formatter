using System.Text;

namespace Csf.Io;

/// <summary>
/// Writes formatted text back to disk using the canonical encoding for the file extension
/// (per spec § 4.1). LF line endings; final newline guaranteed.
/// </summary>
public static class SourceFileWriter
{
    public static async Task WriteAsync(string path, string text, CancellationToken cancellationToken = default)
    {
        var bytes = EncodeForExtension(path, text);
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
    }

    public static void Write(string path, string text)
    {
        var bytes = EncodeForExtension(path, text);
        File.WriteAllBytes(path, bytes);
    }

    internal static byte[] EncodeForExtension(string path, string text)
    {
        var normalized = NormalizeNewlines(text);
        var encoding = SourceEncodingPolicy.CanonicalForExtension(Path.GetExtension(path));
        return encoding switch
        {
            SourceEncoding.Utf8Bom => PrependBytes(
                new byte[] { 0xEF, 0xBB, 0xBF },
                Encoding.UTF8.GetBytes(normalized)),
            SourceEncoding.Utf8NoBom => Encoding.UTF8.GetBytes(normalized),
            SourceEncoding.Utf16Le => PrependBytes(
                Encoding.Unicode.GetPreamble(),
                Encoding.Unicode.GetBytes(normalized)),
            SourceEncoding.Utf16Be => PrependBytes(
                Encoding.BigEndianUnicode.GetPreamble(),
                Encoding.BigEndianUnicode.GetBytes(normalized)),
            _ => throw new InvalidOperationException($"Unsupported encoding: {encoding}"),
        };
    }

    internal static byte[] PrependBytes(byte[] prefix, byte[] body)
    {
        if (prefix.Length == 0)
        {
            return body;
        }
        byte[] result = new byte[prefix.Length + body.Length];
        Buffer.BlockCopy(prefix, 0, result, 0, prefix.Length);
        Buffer.BlockCopy(body, 0, result, prefix.Length, body.Length);
        return result;
    }

    private static string NormalizeNewlines(string text)
    {
        var lf = text.Replace("\r\n", "\n").Replace("\r", "\n");
        if (!lf.EndsWith('\n'))
        {
            lf += "\n";
        }
        return lf;
    }
}
