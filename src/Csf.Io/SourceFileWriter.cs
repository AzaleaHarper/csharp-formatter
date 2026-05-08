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
            SourceEncoding.Utf8Bom => PrependBom(Encoding.UTF8.GetBytes(normalized)),
            SourceEncoding.Utf8NoBom => Encoding.UTF8.GetBytes(normalized),
            SourceEncoding.Utf16Le => Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(normalized)).ToArray(),
            SourceEncoding.Utf16Be => Encoding.BigEndianUnicode.GetPreamble().Concat(Encoding.BigEndianUnicode.GetBytes(normalized)).ToArray(),
            _ => throw new InvalidOperationException($"Unsupported encoding: {encoding}"),
        };
    }

    private static byte[] PrependBom(byte[] body)
    {
        var result = new byte[body.Length + 3];
        result[0] = 0xEF;
        result[1] = 0xBB;
        result[2] = 0xBF;
        Buffer.BlockCopy(body, 0, result, 3, body.Length);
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
