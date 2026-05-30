namespace Csf.Daemon;

/// <summary>
/// Resolves the workspace root for a file's path by walking up the directory tree.
/// Used by the multi-workspace daemon when a format request doesn't carry an
/// explicit <c>workspace</c> hint (#207 M1).
/// </summary>
/// <remarks>
/// Two-pass algorithm. First pass walks parents looking for any <c>*.sln</c> or
/// <c>*.slnx</c>; if found, returns that directory. Second pass (only if the first
/// reached the filesystem root without a match) walks looking for <c>*.csproj</c>.
/// Returns null if neither is found, which the caller treats as file-only mode (no
/// workspace).
/// </remarks>
public static class WorkspaceResolver
{
    /// <summary>
    /// Returns the absolute workspace root for <paramref name="filePath"/>, or
    /// null when no workspace marker is found anywhere up the tree.
    /// </summary>
    public static string? WalkUp(
        string filePath)
    {
        var startDirectory
            = Path.GetDirectoryName(
                Path.GetFullPath(
                    filePath));

        if (startDirectory is null)
        {
            return null;
        }

        var solutionDir
            = WalkUpForExtensions(
                startDirectory,
                [
                    "*.sln",
                    "*.slnx",
                ]);

        if (solutionDir is not null)
        {
            return solutionDir;
        }

        return WalkUpForExtensions(
            startDirectory,
            [
                "*.csproj",
            ]);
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

    private static string? WalkUpForExtensions(
        string startDirectory,
        string[] searchPatterns)
    {
        for (
            string? directory = startDirectory;
            directory is not null;
            directory = Path.GetDirectoryName(directory))
        {
            if (DirectoryHasAny(
                directory,
                searchPatterns))
            {
                return directory;
            }
        }

        return null;
    }
}
