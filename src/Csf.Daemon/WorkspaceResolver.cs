namespace Csf.Daemon;

/// <summary>
/// Finds the workspace root of a file when a request names none: the nearest folder above
/// it with a solution, else the nearest with a project, else the file's own folder, which
/// loads no compilation and so serves the file in syntactic mode under its own
/// <c>.editorconfig</c>.
/// </summary>
public static class WorkspaceResolver
{
    /// <summary>The absolute workspace root for <paramref name="filePath"/>; never null.</summary>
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
            if (DirectoryHasAny(
                directory,
                searchPatterns))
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
        when (exception is IOException
            or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
