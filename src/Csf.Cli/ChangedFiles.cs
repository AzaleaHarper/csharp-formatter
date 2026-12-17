using Csf.Io;

namespace Csf.Cli;

/// <summary>
/// The files a run over git's changes formats: with <c>--staged</c>, the <c>.cs</c> files
/// staged in the index; with <c>--since &lt;rev&gt;</c>, the tracked <c>.cs</c> files that
/// differ from <c>rev</c>, in commits since it or in the working tree. Both keep to the one
/// path given (the current folder when none is): a changed file outside it, or without a
/// formattable extension, is left out, and so is a file git lists that is no longer in the
/// working tree (staged, then deleted). git is asked twice: for the repository the path is in,
/// and for the list.
/// </summary>
/// <remarks>
/// A hook's git variables are kept (<see cref="GitProcess.Run(bool, string?, TimeSpan, string?, string[])"/>):
/// <c>git commit -a</c> and <c>git commit &lt;path&gt;</c> run their hooks against a temporary
/// index, and the hook's csf must read the same one.
/// </remarks>
internal static class ChangedFiles
{
    private static readonly TimeSpan Timeout
        = TimeSpan
            .FromMinutes(
                2);

    /// <summary>
    /// The full paths to format, in git's order. Throws <see cref="FileNotFoundException"/>
    /// for a <paramref name="path"/> that is not there, and <see cref="InvalidOperationException"/>
    /// when git cannot answer (not installed, not a repository, an unknown revision).
    /// </summary>
    public static IReadOnlyList<string> Discover(
        string? path,
        string? since)
    {
        var scope
            = Path
                .GetFullPath(
                    path
                        ?? ".");

        var scopeIsFile
            = File
                .Exists(
                    scope);

        if (!scopeIsFile
            && !Directory
                .Exists(
                    scope))
        {
            throw new FileNotFoundException(
                $"Path not found: {path}");
        }

        var folder
            = scopeIsFile
                ? Path
                    .GetDirectoryName(
                        scope)
                    ?? scope
                : scope;

        var root
            = RepositoryRoot(
                folder,
                path
                    ?? ".");

        List<string> files
            = new();

        foreach (var relative in Listed(
            root,
            since))
        {
            var file
                = Path
                    .GetFullPath(
                        Path
                            .Combine(
                                root,
                                relative));

            if (FileDiscovery
                .IsSupported(
                    file)
                && IsWithin(
                    file,
                    scope,
                    scopeIsFile)
                && File
                    .Exists(
                        file))
            {
                files
                    .Add(
                        file);
            }
        }

        return files;
    }

    private static string RepositoryRoot(
        string folder,
        string shown)
    {
        var result
            = Ask(
                folder,
                "rev-parse",
                "--show-toplevel");

        if (!result
            .Succeeded)
        {
            throw new InvalidOperationException(
                $"{shown} is not in a git repository: {FirstLine(result.StandardError) ?? $"git exited with code {result.ExitCode}"}");
        }

        return result
            .StandardOutput
            .TrimEnd(
                '\n',
                '\r');
    }

    // NUL-separated so that any file name arrives intact; a deleted file has nothing to
    // format, so the filter leaves it out. A revision is only ever a revision to git: one
    // that starts with a dash would otherwise be read as an option.
    private static string[] Listed(
        string root,
        string? since)
    {
        var result
            = since is null
                ? Ask(
                    root,
                    "diff",
                    "--cached",
                    "--name-only",
                    "--diff-filter=ACMR",
                    "-z",
                    "--")
                : Ask(
                    root,
                    "diff",
                    "--name-only",
                    "--diff-filter=ACMR",
                    "-z",
                    "--end-of-options",
                    since,
                    "--");

        if (!result
            .Succeeded)
        {
            throw new InvalidOperationException(
                $"git could not list the changes: {FirstLine(result.StandardError) ?? $"git exited with code {result.ExitCode}"}");
        }

        return result
            .StandardOutput
            .Split(
                '\0',
                StringSplitOptions.RemoveEmptyEntries);
    }

    // Without git's answer the run cannot go on, so no git and no answer in time are errors,
    // not an empty set.
    private static GitResult Ask(
        string folder,
        params string[] arguments)
    {
        var result
            = GitProcess
                .Run(
                    inheritRepository: true,
                    standardInput: null,
                    Timeout,
                    folder,
                    arguments);

        if (result is null)
        {
            throw new InvalidOperationException(
                "git was not found on PATH; --staged and --since ask git which files changed");
        }

        if (result
            .TimedOut)
        {
            throw new InvalidOperationException(
                $"git gave no answer within {Timeout.TotalMinutes:0} minutes");
        }

        return result;
    }

    private static string? FirstLine(
        string text)
    {
        var line
            = text
                .Split(
                    '\n',
                    2)[0]
                .TrimEnd(
                    '\r');

        return line.Length == 0
            ? null
            : line;
    }

    private static bool IsWithin(
        string file,
        string scope,
        bool scopeIsFile)
    {
        if (scopeIsFile)
        {
            return FileDiscovery
                .PathComparer
                .Equals(
                    file,
                    scope);
        }

        var folder
            = scope
                .EndsWith(
                    Path.DirectorySeparatorChar)
                ? scope
                : $"{scope}{Path.DirectorySeparatorChar}";

        return file
            .StartsWith(
                folder,
                FileDiscovery.PathComparison);
    }
}
