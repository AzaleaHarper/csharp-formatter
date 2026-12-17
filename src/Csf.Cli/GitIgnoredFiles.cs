using Csf.Io;

namespace Csf.Cli;

/// <summary>
/// The files of a directory walk that git ignores, as git itself says: one
/// <c>git check-ignore</c> for each repository the walk reaches, every file asked of the
/// nearest repository at or above it. A file git tracks is never ignored, whatever pattern
/// matches it. A repository inside the walk (a clone, a submodule) is skipped whole when the
/// repository around it ignores its folder. The walked directory counts as named: when its
/// repository ignores it, that repository's rules are not applied, so a walk of an ignored
/// folder takes its files.
/// </summary>
/// <remarks>
/// An ignored file is skipped because git could not restore it if csf changed it. When git
/// cannot answer for a repository (not installed, a repository it refuses as another user's,
/// no answer in time) every file found there is taken and a warning says so (spec § 15).
/// </remarks>
internal static class GitIgnoredFiles
{
    private static readonly TimeSpan Timeout
        = TimeSpan
            .FromMinutes(
                2);

    /// <summary>
    /// Of <paramref name="files"/>, full paths a walk from <paramref name="start"/> found, those
    /// git ignores. <paramref name="warn"/> hears of each repository git could not answer for.
    /// </summary>
    public static HashSet<string> Among(
        IReadOnlyList<string> files,
        string start,
        Action<string>? warn)
    {
        HashSet<string> ignored
            = new(
                FileDiscovery.PathComparer);

        if (files.Count == 0)
        {
            return ignored;
        }

        WorkTrees workTrees
            = new();

        var startDirectory
            = Path
                .TrimEndingDirectorySeparator(
                    Path
                        .GetFullPath(
                            start));

        // Each repository's files, by the nearest repository at or above each file; a file in
        // no repository is taken.
        Dictionary<string, List<string>> filesByRoot
            = new(
                FileDiscovery.PathComparer);

        foreach (var file in files)
        {
            if (workTrees
                    .RootOf(
                        Path
                            .GetDirectoryName(
                                file)!) is { } root)
            {
                Collection(
                    filesByRoot,
                    root)
                    .Add(
                        file);
            }
        }

        if (filesByRoot.Count == 0)
        {
            return ignored;
        }

        // What each repository is asked, relative to its root: its files; the folder of each
        // repository nested in it below the walked directory; and the walked directory itself.
        Dictionary<string, List<string>> questions
            = new(
                FileDiscovery.PathComparer);

        foreach (var (root, rootFiles) in filesByRoot)
        {
            Collection(
                questions,
                root)
                .AddRange(
                    rootFiles
                        .Select(
                            file => Relative(
                                file,
                                root)));
        }

        Dictionary<string, string?> parentRoots
            = new(
                FileDiscovery.PathComparer);

        Queue<string> nested
            = new(
                filesByRoot
                    .Keys);

        while (nested
            .TryDequeue(
                out var root))
        {
            if (parentRoots
                .ContainsKey(
                    root)
                || !IsBelow(
                    startDirectory,
                    root))
            {
                continue;
            }

            var parentRoot
                = workTrees
                    .RootOf(
                        Path
                            .GetDirectoryName(
                                root)!);

            parentRoots[root]
                = parentRoot;

            if (parentRoot is not null)
            {
                Collection(
                    questions,
                    parentRoot)
                    .Add(
                        Relative(
                            root,
                            parentRoot));

                nested
                    .Enqueue(
                        parentRoot);
            }
        }

        var enclosingRoot
            = workTrees
                .RootOf(
                    startDirectory);

        var startQuestion
            = enclosingRoot is null
                || FileDiscovery
                    .PathComparer
                    .Equals(
                        enclosingRoot,
                        startDirectory)
                ? null
                : Relative(
                    startDirectory,
                    enclosingRoot);

        if (startQuestion is not null)
        {
            Collection(
                questions,
                enclosingRoot!)
                .Add(
                    startQuestion);
        }

        // Null for a repository git could not answer for, or whose rules do not apply.
        Dictionary<string, HashSet<string>?> answers
            = new(
                FileDiscovery.PathComparer);

        foreach (var (root, paths) in questions)
        {
            answers[root]
                = Ask(
                    paths,
                    root,
                    warn);
        }

        if (startQuestion is not null
            && answers[enclosingRoot!] is { } enclosingAnswers
            && enclosingAnswers
                .Contains(
                    startQuestion))
        {
            answers[enclosingRoot!]
                = null;
        }

        foreach (var (root, rootFiles) in filesByRoot)
        {
            var skippedWhole
                = IsSkippedWhole(
                    answers,
                    parentRoots,
                    root);

            var rootAnswers
                = answers[root];

            foreach (var file in rootFiles)
            {
                if (skippedWhole
                    || rootAnswers is not null
                        && rootAnswers
                            .Contains(
                                Relative(
                                    file,
                                    root)))
                {
                    ignored
                        .Add(
                            file);
                }
            }
        }

        return ignored;
    }

    private static List<string> Collection(
        Dictionary<string, List<string>> collections,
        string root)
    {
        if (!collections
            .TryGetValue(
                root,
                out var collection))
        {
            collection
                = [];

            collections[root]
                = collection;
        }

        return collection;
    }

    // True when `directory` lies below `ancestor`, not at it.
    private static bool IsBelow(
        string ancestor,
        string directory)
    {
        var relative
            = Path
                .GetRelativePath(
                    ancestor,
                    directory);

        return relative != "."
            && relative != ".."
            && !relative
                .StartsWith(
                    $"..{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal)
            && !Path
                .IsPathRooted(
                    relative);
    }

    // The paths of `paths` git ignores in the repository at `root`, or null when it could not
    // say. check-ignore exits 0 when it ignores any of them, 1 when it ignores none.
    private static HashSet<string>? Ask(
        List<string> paths,
        string root,
        Action<string>? warn)
    {
        var result
            = GitProcess
                .Run(
                    string
                        .Concat(
                            paths
                                .Select(
                                    path => $"{path}\0")),
                    Timeout,
                    root,
                    "check-ignore",
                    "-z",
                    "--stdin");

        var reason
            = result switch
            {
                null => "git was not found",

                {
                    TimedOut: true
                } => $"git gave no answer within {Timeout.TotalMinutes:0} minutes",

                {
                    ExitCode: 0
                        or 1
                } => null,
                _ => FirstLine(
                    result
                        .StandardError)
                    ?? $"git exited with code {result.ExitCode}",
            };

        if (reason is not null)
        {
            warn
                ?.Invoke(
                    $"csf: could not ask git which files it ignores in {root} ({reason}); every file found there is taken");

            return null;
        }

        return result!
            .StandardOutput
            .Split(
                '\0',
                StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(
                StringComparer.Ordinal);
    }

    private static string? FirstLine(
        string text)
        => text
            .Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries
                    | StringSplitOptions.TrimEntries)
            .FirstOrDefault();

    // A repository nested below the walked directory whose folder the repository around it
    // ignores, or that lies in such a repository.
    private static bool IsSkippedWhole(
        Dictionary<string, HashSet<string>?> answers,
        Dictionary<string, string?> parentRoots,
        string root)
    {
        while (parentRoots
            .TryGetValue(
                root,
                out var parentRoot)
            && parentRoot is not null)
        {
            if (answers[parentRoot] is { } parentAnswers
                && parentAnswers
                    .Contains(
                        Relative(
                            root,
                            parentRoot)))
            {
                return true;
            }

            root
                = parentRoot;
        }

        return false;
    }

    // A path as git takes it from the repository's root: relative, with `/` between names
    // (on Windows git reads a backslash as a separator only in some places).
    private static string Relative(
        string path,
        string root)
    {
        var relative
            = Path
                .GetRelativePath(
                    root,
                    path);

        return Path.DirectorySeparatorChar == '\\'
            ? relative
                .Replace(
                    '\\',
                    '/')
            : relative;
    }

    // The root of the nearest work tree at or above a directory: the nearest directory holding
    // `.git`, a folder in a repository, a file in a submodule or a linked work tree. Each
    // directory is looked at once.
    private sealed class WorkTrees
    {
        private readonly Dictionary<string, string?> _roots
            = new(
                FileDiscovery.PathComparer);

        public string? RootOf(
            string directory)
        {
            List<string> unknown
                = [];

            string? root
                = null;

            for (
                string? current = directory;
                current is not null;
                current
                    = Path
                        .GetDirectoryName(
                            current))
            {
                if (_roots
                    .TryGetValue(
                        current,
                        out var known))
                {
                    root
                        = known;

                    break;
                }

                unknown
                    .Add(
                        current);

                var git
                    = Path
                        .Combine(
                            current,
                            ".git");

                if (Directory
                    .Exists(
                        git)
                    || File
                        .Exists(
                            git))
                {
                    root
                        = current;

                    break;
                }
            }

            foreach (var seen in unknown)
            {
                _roots[seen]
                    = root;
            }

            return root;
        }
    }
}
