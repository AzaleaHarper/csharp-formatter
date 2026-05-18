namespace Csf.Cli;

/// <summary>
/// Resolves command-line paths into the set of formattable files. Plan 1: only `.cs`.
/// Future plans add `.csx`, `.cshtml`, `.razor`.
/// </summary>
public static class FileDiscovery
{
    private static readonly string[] SupportedExtensions =
    [
        ".cs"
    ];

    public static IEnumerable<string> Discover(
        IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            yield break;
        }

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                if (IsSupported(path))
                {
                    yield return Path.GetFullPath(path);
                }

                continue;
            }

            if (Directory.Exists(path))
            {
                foreach (var ext in SupportedExtensions)
                {
                    foreach (var found in Directory.EnumerateFiles(path, $"*{ext}", SearchOption.AllDirectories))
                    {
                        yield return Path.GetFullPath(found);
                    }
                }

                continue;
            }

            throw new FileNotFoundException(
                $"Path not found: {path}");
        }
    }

    private static bool IsSupported(
        string path)
        => SupportedExtensions
            .Any(
                ext =>
                path
                    .EndsWith(
                        ext,
                        StringComparison.OrdinalIgnoreCase));
}
