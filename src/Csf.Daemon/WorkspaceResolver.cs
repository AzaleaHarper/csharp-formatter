namespace Csf.Daemon;

/// <summary>
/// Resolves the workspace root for a file's path by walking up the directory tree.
/// Used by the multi-workspace daemon when a format request doesn't carry an
/// explicit <c>workspace</c> hint (#207 M1).
/// </summary>
/// <remarks>
/// Total: every path resolves to a workspace root; never null. Three tiers, in
/// priority order. First pass walks parents looking for any <c>*.sln</c> or
/// <c>*.slnx</c>; if found, returns that directory. Second pass (only if the first
/// reached the filesystem root without a match) walks looking for <c>*.csproj</c>.
/// When neither marker is found anywhere up-tree, the fallback is the file's own
/// directory — a synthesized root that loads no <c>Compilation</c>, so the pooled
/// session degrades to file-only/syntactic mode while still honoring that
/// directory's editorconfig (daemon-default spec §4/§5).
/// </remarks>
public static class WorkspaceResolver
{
    /// <summary>
    /// Returns the absolute workspace root for <paramref name="filePath"/>. Total:
    /// a <c>*.sln</c>/<c>*.slnx</c> ancestor wins, else a <c>*.csproj</c> ancestor,
    /// else the file's own directory. Never null — every path resolves to some
    /// pooled workspace root.
    /// </summary>
    public static string WalkUp(
        string filePath)
    {
        var fullPath
            = Path
                .GetFullPath(
                    filePath);

        var startDirectory
            = Path
                .GetDirectoryName(
                    fullPath);

        if (startDirectory is null)
        {
            return fullPath;
        }

        var solutionDir
            = WalkUpForExtensions(
                [
                    "*.sln",
                    "*.slnx",
                ],
                startDirectory);

        if (solutionDir is not null)
        {
            return solutionDir;
        }

        var projectDir
            = WalkUpForExtensions(
                [
                    "*.csproj",
                ],
                startDirectory);

        return projectDir
            ?? startDirectory;
    }

    private static string? WalkUpForExtensions(
        string[] searchPatterns,
        string startDirectory)
    {
        for (
            string? directory = startDirectory;
            directory is not null;
            directory
                = Path
                    .GetDirectoryName(
                        directory))
        {
            if (DirectoryHasAny(directory, searchPatterns))
            {
                return directory;
            }
        }

        return null;
    }

    private static bool DirectoryHasAny(
        string directory,
        string[] searchPatterns)
    {
        try
        {
            foreach (var pattern in searchPatterns)
            {
                if (Directory
                    .EnumerateFiles(
                        directory,
                        pattern,
                        SearchOption.TopDirectoryOnly)
                    .Any())
                {
                    return true;
                }
            }

            return false;
        }
        catch (Exception exception)
        when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
