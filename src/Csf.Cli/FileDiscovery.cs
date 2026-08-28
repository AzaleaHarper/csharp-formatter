namespace Csf.Cli;

/// <summary>
/// Resolves command-line paths into the set of formattable files. Plan 1: only `.cs`.
/// Future plans add `.csx`, `.cshtml`, `.razor`.
/// </summary>
public static class FileDiscovery
{
    // MSBuild output directories. Files under these (auto-generated
    // AssemblyInfo, GlobalUsings, the source generator's emitted .cs, the
    // NuGet restore markers) are regenerated on every build and must never be
    // formatted: reformatting them is wasted work AND can break the build
    // (e.g. a generated `[assembly: …]` const-interpolated-string that only
    // compiles under the project's effective LangVersion, which csf doesn't
    // re-derive). `dotnet format` excludes these for the same reason.
    private static readonly string[] ExcludedDirectorySegments =
    [
        "bin",
        "obj",
    ];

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
                // An explicitly-named file is always honoured, even under
                // bin/obj — the directory skip applies only to recursive
                // directory enumeration.
                if (IsSupported(path))
                {
                    yield return Path.GetFullPath(path);
                }

                continue;
            }

            if (Directory.Exists(path))
            {
                foreach (var found in SupportedFilesUnder(path))
                {
                    yield return found;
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
            .Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> SupportedFilesUnder(
        string directory)
    {
        foreach (var ext in SupportedExtensions)
        {
            foreach (var found in Directory
                    .EnumerateFiles(
                        directory,
                        $"*{ext}",
                        SearchOption.AllDirectories))
            {
                if (IsUnderExcludedDirectory(found))
                {
                    continue;
                }

                yield return Path.GetFullPath(found);
            }
        }
    }

    private static bool IsUnderExcludedDirectory(
        string path)
        => path
            .Split(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar)
            .Any(
                segment =>
                    ExcludedDirectorySegments
                        .Contains(
                            segment,
                            StringComparer.OrdinalIgnoreCase));
}
