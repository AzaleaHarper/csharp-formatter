namespace Csf.Domain;

/// <summary>The line endings a file already uses.</summary>
public enum LineEndingStyle
{
    /// <summary>The file has no line break.</summary>
    None,
    /// <summary>Every line break is LF.</summary>
    Lf,
    /// <summary>Every line break is CRLF.</summary>
    Crlf,
    /// <summary>CRLF and LF both occur, or a lone CR does.</summary>
    Mixed,
}

/// <summary>
/// csf keeps each file's own line endings (ruling 2026-12-12). A file's line endings
/// follow its checkout, not its content: git with <c>core.autocrlf</c> gives the same
/// commit CRLF on Windows and LF on Linux, so converting a file to one kind would change
/// every line for one of the two, and the newlines inside a multi-line verbatim or raw
/// string are part of the string's value. A pure-CRLF file is formatted as LF and turned
/// back into CRLF; both steps are one-to-one, so every token, string contents included,
/// comes back byte for byte. A mixed file is left unchanged: csf cannot tell which kind
/// it means. <c>end_of_line</c> decides only for a file with no line break yet.
/// </summary>
public static class LineEndings
{
    public static LineEndingStyle Detect(
        string text)
    {
        var crlfCount
            = 0;

        var lfCount
            = 0;

        for (
            var index = 0;
            index < text.Length;
            index++)
        {
            if (text[index] == '\n')
            {
                lfCount++;
            }
            else if (text[index] == '\r')
            {
                if (index + 1
                        >= text
                            .Length
                    || text[index + 1] != '\n')
                {
                    return LineEndingStyle.Mixed;
                }

                crlfCount++;

                index++;
            }
        }

        if (crlfCount > 0
            && lfCount > 0)
        {
            return LineEndingStyle.Mixed;
        }

        if (crlfCount > 0)
        {
            return LineEndingStyle.Crlf;
        }

        return lfCount > 0
            ? LineEndingStyle.Lf
            : LineEndingStyle.None;
    }

    /// <summary>
    /// The line ending csf writes: the file's own when it has one kind, otherwise
    /// <paramref name="configured"/> (<c>end_of_line</c>, or csf's LF default).
    /// </summary>
    public static LineEnding Effective(
        LineEnding configured,
        LineEndingStyle style)
        => style switch
        {
            LineEndingStyle.Crlf => LineEnding.Crlf,
            LineEndingStyle.Lf => LineEnding.Lf,
            _ => configured,
        };

    /// <summary>
    /// The text the pipeline formats: a pure-CRLF file as LF (the renderer and the
    /// round-trip check work in LF); any other file unchanged.
    /// </summary>
    public static string ForPipeline(
        LineEndingStyle style,
        string text)
        => style == LineEndingStyle.Crlf
            ? text
                .Replace(
                    "\r\n",
                    "\n")
            : text;
}
