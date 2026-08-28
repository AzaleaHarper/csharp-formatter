using System.Diagnostics;

namespace Csf.Io;

/// <summary>
/// Resolves, via <c>git blame --porcelain</c>, which author last touched each line
/// of a file — used by TODO author tagging. Every failure mode (not a git repo,
/// <c>git</c> not on <c>PATH</c>, a non-zero exit, a timeout) resolves to
/// <c>null</c> ("blame unavailable"); blame never throws into the format pipeline.
/// </summary>
/// <remarks>
/// A line not yet committed has no committed author; it is mapped instead to the
/// current <c>git config user.email</c> handle — the person currently editing —
/// so a freshly written TODO is tagged on the first format. When that config is
/// unset the line maps to <c>null</c> (left untagged).
/// </remarks>
public static class GitBlameProvider
{
    private const int TimeoutMilliseconds
        = 10_000;

    /// <summary>
    /// Returns a 1-based <c>line → handle?</c> map for <paramref name="filePath"/>.
    /// A <c>null</c> value marks a line for which no handle could be resolved.
    /// Returns <c>null</c> entirely when blame is unavailable for any reason.
    /// </summary>
    public static IReadOnlyDictionary<int, string?>? Blame(
        string filePath)
    {
        try
        {
            var workingDirectory
                = Path
                    .GetDirectoryName(
                        Path
                            .GetFullPath(
                                filePath));

            var porcelain
                = RunGit(
                    workingDirectory,
                    "blame",
                    "--porcelain",
                    Path
                        .GetFileName(
                            filePath));

            if (porcelain is null)
            {
                return null;
            }

            return Parse(
                CurrentUserHandle(
                    workingDirectory),
                porcelain);
        }
        catch
        {
            return null;
        }
    }

    private static string? RunGit(
        string? workingDirectory,
        params string[] arguments)
    {
        ProcessStartInfo processStartInfo
            = new(
                "git")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = workingDirectory,
            };

        foreach (var argument in arguments)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    argument);
        }

        using var process
            = Process
                .Start(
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
        string? currentUserHandle,
        string porcelain)
    {
        Dictionary<int, string?> lineToHandle
            = new();

        Dictionary<string, string?> shaToHandle
            = new();

        var currentSha
            = "";

        var currentFinalLine
            = 0;

        foreach (var rawLine in porcelain
                .Split(
                    '\n'))
        {
            if (IsHeaderLine(out var finalLine, rawLine, out var sha))
            {
                currentSha
                    = sha;

                currentFinalLine
                    = finalLine;

                // An all-zero sha marks a line not yet committed — attribute it
                // to whoever is editing now rather than to no one.
                if (sha.All(character => character == '0'))
                {
                    shaToHandle[sha]
                        = currentUserHandle;
                }

                continue;
            }

            if (rawLine.StartsWith("author-mail ", StringComparison.Ordinal))
            {
                // The committed-line handle — skip the uncommitted sentinel,
                // already resolved to the current user above.
                if (!shaToHandle
                    .ContainsKey(
                        currentSha))
                {
                    shaToHandle[currentSha]
                        = EmailLocalPart(
                            rawLine["author-mail ".Length..]);
                }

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
        finalLine
            = 0;

        sha
            = "";

        var parts
            = rawLine
                .Split(
                    ' ');

        if (parts.Length < 3
            || parts[0].Length != 40)
        {
            return false;
        }

        if (!int
            .TryParse(
                parts[2],
                out finalLine))
        {
            return false;
        }

        sha
            = parts[0];

        return true;
    }

    /// <summary>The local-part of an <c>&lt;local@domain&gt;</c> / <c>local@domain</c>.</summary>
    private static string EmailLocalPart(
        string email)
    {
        var trimmed
            = email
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

    /// <summary>The current <c>git config user.email</c> as a handle, or null.</summary>
    private static string? CurrentUserHandle(
        string? workingDirectory)
    {
        var email
            = RunGit(
                workingDirectory,
                "config",
                "user.email")
                ?.Trim();

        return string
            .IsNullOrEmpty(
                email)
            ? null
            : EmailLocalPart(
                email);
    }
}
