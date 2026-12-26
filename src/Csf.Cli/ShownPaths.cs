namespace Csf.Cli;

/// <summary>
/// How a run names a file in the lines it prints: the way the path that chose it was typed.
/// A file under a relative path is named from the working folder, a file under an absolute
/// path by its full path. A file no path names (a caller in another file that a parameter
/// reorder rewrites, a file git reports for <c>--staged</c> or <c>--since</c>) is named from
/// the working folder, unless every path given was absolute.
/// </summary>
internal sealed class ShownPaths
{
    private readonly bool _othersAreRelative;

    private readonly IReadOnlyList<(string Folder, bool IsRelative)> _typed;

    private readonly string _workingDirectory;

    private ShownPaths(
        bool othersAreRelative,
        IReadOnlyList<(string Folder, bool IsRelative)> typed,
        string workingDirectory)
    {
        _othersAreRelative
            = othersAreRelative;

        _typed
            = typed;

        _workingDirectory
            = workingDirectory;
    }

    /// <summary>
    /// The names for a run that was given <paramref name="typedPaths"/> (files, folders or
    /// globs, as typed) in <paramref name="workingDirectory"/>.
    /// </summary>
    public static ShownPaths For(
        IReadOnlyList<string> typedPaths,
        string workingDirectory)
    {
        List<(string Folder, bool IsRelative)> typed
            = [];

        foreach (var typedPath in typedPaths)
        {
            typed.Add(
                (Path.GetFullPath(
                     FileDiscovery.LiteralPart(typedPath),
                     workingDirectory),
                 !Path.IsPathRooted(typedPath)));
        }

        return new ShownPaths(
            typed.Count == 0
                || typed.Any(path => path.IsRelative),
            typed,
            workingDirectory);
    }

    /// <summary>The name <paramref name="path"/> is printed under.</summary>
    public string Of(
        string path)
    {
        var fullPath
            = Path.GetFullPath(
                path,
                _workingDirectory);

        foreach (var (folder, isRelative) in _typed)
        {
            if (IsAtOrUnder(
                folder,
                fullPath))
            {
                return isRelative
                    ? FromWorkingDirectory(fullPath)
                    : fullPath;
            }
        }

        return _othersAreRelative
            ? FromWorkingDirectory(fullPath)
            : fullPath;
    }

    private static bool IsAtOrUnder(
        string folder,
        string fullPath)
    {
        var trimmed
            = Path.TrimEndingDirectorySeparator(folder);

        if (fullPath.Equals(
            trimmed,
            FileDiscovery.PathComparison))
        {
            return true;
        }

        // A root keeps its separator when trimmed, every other folder gets one here.
        var prefix
            = Path.EndsInDirectorySeparator(trimmed)
            ? trimmed
            : $"{trimmed}{Path.DirectorySeparatorChar}";

        return fullPath.StartsWith(
            prefix,
            FileDiscovery.PathComparison);
    }

    private string FromWorkingDirectory(
        string fullPath)
        => Path.GetRelativePath(
            _workingDirectory,
            fullPath);
}
