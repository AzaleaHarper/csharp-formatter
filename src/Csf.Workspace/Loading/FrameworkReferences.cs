using System.Runtime.InteropServices;

namespace Csf.Workspace.Loading;

/// <summary>
/// Resolves the shared-framework ("BCL") reference assemblies for a target framework.
/// The shared framework is absent from <c>project.assets.json</c>; its reference
/// assemblies live in the SDK install under
/// <c>packs/Microsoft.NETCore.App.Ref/&lt;version&gt;/ref/&lt;tfm&gt;</c>. When that pack
/// cannot be located, the running runtime's trusted-platform-assemblies list is used —
/// a superset that is accurate enough for symbol resolution.
/// </summary>
public static class FrameworkReferences
{
    private const string RefPackName = "Microsoft.NETCore.App.Ref";

    public static IReadOnlyList<string> RefAssemblies(
        TargetFramework targetFramework)
    {
        var refPackAssemblies = RefPackAssemblies(
            targetFramework);

        return refPackAssemblies.Count > 0
            ? refPackAssemblies
            : TrustedPlatformAssemblies();
    }

    private static List<string> RefPackAssemblies(
        TargetFramework targetFramework)
    {
        var version
            = targetFramework
                .NetVersion;

        if (version is null)
        {
            return [];
        }

        var refPackRoot = Path.Combine(
            DotnetRoot(),
            "packs",
            RefPackName);

        if (!Directory.Exists(
            refPackRoot))
        {
            return [];
        }

        var refDirectory = NewestRefDirectory(
            version
                .Major,
            targetFramework
                .BaseMoniker,
            refPackRoot);

        if (refDirectory is null)
        {
            return [];
        }

        return Directory
            .EnumerateFiles(
                refDirectory,
                "*.dll")
            .ToList();
    }

    private static string DotnetRoot()
    {
        var dotnetRoot = Environment.GetEnvironmentVariable(
            "DOTNET_ROOT");

        if (!string.IsNullOrEmpty(
            dotnetRoot))
        {
            return dotnetRoot;
        }

        var runtimeDirectory = RuntimeEnvironment.GetRuntimeDirectory();

        var sharedVersion = Path.GetDirectoryName(
            runtimeDirectory
                .TrimEnd(
                    Path.DirectorySeparatorChar));

        var shared = Path.GetDirectoryName(
            sharedVersion);

        return Path.GetDirectoryName(shared) ?? runtimeDirectory;
    }

    private static List<string> TrustedPlatformAssemblies()
    {
        if (AppContext.GetData(
                "TRUSTED_PLATFORM_ASSEMBLIES") is not string trustedPlatformAssemblies)
        {
            return [];
        }

        return trustedPlatformAssemblies
            .Split(
                Path.PathSeparator,
                StringSplitOptions.RemoveEmptyEntries)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            .ToList();
    }

    private static bool MatchesMajor(
        int major,
        string versionDirectory)
        => ParsedVersion(
            versionDirectory) is { } version
            && version.Major == major;

    private static Version? ParsedVersion(
        string versionDirectory)
    {
        var name = Path.GetFileName(
            versionDirectory);

        return Version.TryParse(
            name,
            out var version)
            ? version
            : null;
    }

    private static string? NewestRefDirectory(
        int major,
        string moniker,
        string refPackRoot)
        => Directory
            .EnumerateDirectories(
                refPackRoot)
            .Where(directory => MatchesMajor(major, directory))
            .OrderByDescending(directory => ParsedVersion(directory) ?? new Version(0, 0))
            .Select(directory => Path.Combine(directory, "ref", moniker))
            .FirstOrDefault(
                Directory.Exists);
}
