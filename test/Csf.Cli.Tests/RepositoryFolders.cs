namespace Csf.Cli.Tests;

/// <summary>
/// Where the repository these tests were built from keeps its files, for the tests that read
/// its sources or run its scripts.
/// </summary>
internal static class RepositoryFolders
{
    /// <summary>
    /// The repository's top folder: the nearest folder above the test assembly that holds
    /// csf's project file.
    /// </summary>
    public static string Root()
    {
        for (DirectoryInfo? folder
                 = new(AppContext.BaseDirectory);
             folder is not null;
             folder = folder.Parent)
        {
            if (File.Exists(
                Path.Combine(
                    folder.FullName,
                    "src",
                    "Csf.Cli",
                    "Csf.Cli.csproj")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException(
            $"the tests do not run inside the csf repository: no src/Csf.Cli/Csf.Cli.csproj above {AppContext.BaseDirectory}");
    }

    /// <summary>The folder of the repository's scripts.</summary>
    public static string Scripts()
        => Path.Combine(
            Root(),
            "scripts");
}
