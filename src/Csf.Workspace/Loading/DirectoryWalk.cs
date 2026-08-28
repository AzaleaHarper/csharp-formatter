namespace Csf.Workspace.Loading;

/// <summary>
/// Yields a directory and each of its ancestors up to the filesystem root.
/// </summary>
internal static class DirectoryWalk
{
    /// <summary>
    /// Yields <paramref name="startDirectory"/>, then each parent directory, stopping
    /// when <see cref="Path.GetDirectoryName(string)"/> returns <c>null</c>.
    /// </summary>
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
