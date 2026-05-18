using System.Diagnostics;

namespace Csf.Io;

/// <summary>
/// Resolves, via <c>git blame --porcelain</c>, which author last touched each line
/// of a file — used by TODO author tagging. Every failure mode (not a git repo,
/// <c>git</c> not on <c>PATH</c>, a non-zero exit, a timeout) resolves to
/// <c>null</c> ("blame unavailable"); blame never throws into the format pipeline.
/// </summary>
public static class GitBlameProvider
{
    private const int TimeoutMilliseconds = 10_000;

    /// <summary>
    /// Returns a 1-based <c>line → handle?</c> map for <paramref name="filePath"/>.
    /// A <c>null</c> value marks a line not yet committed. Returns <c>null</c>
    /// entirely when blame is unavailable for any reason.
    /// </summary>
    public static IReadOnlyDictionary<int, string?>? Blame(
        string filePath)
    {
        try
        {
            var porcelain = RunBlame(
                filePath);

            return porcelain is null
                ? null
                : Parse(
                    porcelain);
        }
        catch
        {
            return null;
        }
    }

    private static string? RunBlame(
        string filePath)
    {
        var processStartInfo = new ProcessStartInfo(
            "git")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(
                Path.GetFullPath(
                    filePath)),
        };

        processStartInfo
            .ArgumentList
            .Add(
                "blame");

        processStartInfo
            .ArgumentList
            .Add(
                "--porcelain");

        processStartInfo
            .ArgumentList
            .Add(
                Path.GetFileName(
                filePath));

        using var process = Process.Start(
            processStartInfo);

        if (process is null)
        {
            return null;
        }

        var standardOutput
            = process
                .StandardOutput
                .ReadToEnd();

        if (!process
            .WaitForExit(
                TimeoutMilliseconds))
        {
            process
                .Kill(
                    entireProcessTree: true);

            return null;
        }

        return process.ExitCode == 0
            ? standardOutput
            : null;
    }

    private static Dictionary<int, string?> Parse(
        string porcelain)
    {
        var lineToHandle = new Dictionary<int, string?>();

        var shaToHandle = new Dictionary<string, string?>();

        var currentSha = "";

        var currentFinalLine = 0;

        foreach (var rawLine in porcelain.Split('\n'))
        {
            if (IsHeaderLine(out var finalLine, rawLine, out var sha))
            {
                currentSha = sha;

                currentFinalLine = finalLine;

                continue;
            }

            if (rawLine.StartsWith("author-mail ", StringComparison.Ordinal))
            {
                shaToHandle[currentSha] = HandleFromAuthorMail(
                    rawLine["author-mail ".Length..],
                    currentSha);

                continue;
            }

            // The tab-prefixed content line closes a block — record the mapping.
            if (rawLine.StartsWith('\t'))
            {
                lineToHandle[currentFinalLine]
                    = shaToHandle
                        .GetValueOrDefault(
                            currentSha);
            }
        }

        return lineToHandle;
    }

    private static bool IsHeaderLine(
        out int finalLine,
        string rawLine,
        out string sha)
    {
        finalLine = 0;

        sha = "";

        var parts
            = rawLine
                .Split(
                    ' ');

        if (parts.Length < 3
            || parts[0].Length != 40)
        {
            return false;
        }

        if (!int.TryParse(
            parts[2],
            out finalLine))
        {
            return false;
        }

        sha = parts[0];

        return true;
    }

    private static string? HandleFromAuthorMail(
        string authorMail,
        string sha)
    {
        // An all-zero sha marks an uncommitted line — no committed author.
        if (sha.All(character => character == '0'))
        {
            return null;
        }

        // author-mail is `<local@domain>`; the handle is the local-part.
        var trimmed
            = authorMail
                .Trim()
                .Trim(
                    '<',
                    '>');

        var atIndex
            = trimmed
                .IndexOf(
                    '@');

        return atIndex > 0
            ? trimmed[..atIndex]
            : trimmed;
    }
}
