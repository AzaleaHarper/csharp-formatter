namespace Csf.Workspace.Loading;

/// <summary>
/// Yields a directory and each of its ancestors up to the filesystem root.
/// </summary>
internal static class DirectoryWalk
{
    public static IEnumerable<string> Ancestors(
        string startDirectory)
    {
        var directory
            = startDirectory;

        while (directory is not null)
        {
            yield return directory;

            directory
                = Path
                    .GetDirectoryName(
                        directory);
        }
    }
}
