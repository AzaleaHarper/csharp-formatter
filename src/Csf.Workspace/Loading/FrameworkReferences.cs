using System.Runtime.InteropServices;

namespace Csf.Workspace.Loading;

/// <summary>
/// Resolves the shared-framework reference assemblies for a target framework. The
/// shared-framework ref packs are absent from <c>project.assets.json</c>'s
/// <c>targets</c> section (they're SDK-shipped, not NuGet packages); they live in
/// the SDK install under <c>packs/&lt;Name&gt;.Ref/&lt;version&gt;/ref/&lt;tfm&gt;</c>.
/// </summary>
/// <remarks>
/// Each <c>&lt;FrameworkReference&gt;</c> in a project (explicit OR implicit from
/// the SDK type — e.g. <c>Microsoft.NET.Sdk.Web</c> implies
/// <c>Microsoft.AspNetCore.App</c>) corresponds to one ref-pack name. csf reads
/// the SDK-resolved list from <c>project.frameworks.&lt;tfm&gt;.frameworkReferences</c>
/// in <c>project.assets.json</c> (see <see cref="AssetsFile.FrameworkReferences"/>).
/// </remarks>
public static class FrameworkReferences
{
    private const string DefaultRefPackName
        = "Microsoft.NETCore.App";

    private const string RefPackSuffix
        = ".Ref";

    /// <summary>
    /// The BCL ref-pack assemblies (Microsoft.NETCore.App) for
    /// <paramref name="targetFramework"/>. Equivalent to a project with only the
    /// default framework reference and no explicit ones — back-compat shape that
    /// callers without an <see cref="AssetsFile"/> can still use.
    /// </summary>
    public static IReadOnlyList<string> RefAssemblies(
        TargetFramework targetFramework)
        => RefAssembliesFor(DefaultRefPackName, targetFramework);

    /// <summary>
    /// The ref-pack assemblies for a specific shared-framework name (e.g.
    /// <c>Microsoft.AspNetCore.App</c>) at <paramref name="targetFramework"/>.
    /// Returns an empty list when the pack is not installed under any known
    /// dotnet root.
    /// </summary>
    public static IReadOnlyList<string> RefAssembliesFor(
        string frameworkReferenceName,
        TargetFramework targetFramework)
    {
        var version
            = targetFramework
                .NetVersion;

        if (version is null)
        {
            // For non-net{N}.{M} monikers (netstandard2.0, net48) only the TPA
            // fallback is meaningful, and only for the BCL.
            return frameworkReferenceName == DefaultRefPackName
                ? TrustedPlatformAssemblies()
                : [];
        }

        var refPackName
            = $"{frameworkReferenceName}{RefPackSuffix}";

        foreach (var dotnetRoot in DotnetRoots())
        {
            var refPackRoot
                = Path.Combine(
                    dotnetRoot,
                    "packs",
                    refPackName);

            if (!Directory.Exists(
                refPackRoot))
            {
                continue;
            }

            var refDirectory
                = NewestRefDirectory(
                    version
                        .Major,
                    targetFramework
                        .BaseMoniker,
                    refPackRoot);

            if (refDirectory is null)
            {
                continue;
            }

            // Sort by path: Directory.EnumerateFiles returns filesystem order, which
            // varies between runs. An unstable reference ORDER makes Roslyn resolve some
            // ambiguous symbols differently from one run to the next, flipping a semantic
            // rewriter's output — a non-deterministic format (see the workspace
            // correctness notes). A deterministic order keeps the formatter idempotent.
            return Directory
                .EnumerateFiles(
                    refDirectory,
                    "*.dll")
                .OrderBy(
                    path => path,
                    StringComparer.Ordinal)
                .ToList();
        }

        // Last-resort fallback for the BCL: the TPA assemblies the host runtime
        // has loaded. Useful for csf running outside a full SDK install.
        return frameworkReferenceName == DefaultRefPackName
            ? TrustedPlatformAssemblies()
            : [];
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

    // Every dotnet root we can probe, in priority order: the explicit env-var,
    // the system root, and the user-local root. Real installations frequently
    // split between the two — e.g. the SDK in /usr/share/dotnet but ref packs
    // for newer frameworks (AspNetCore.App) under ~/.dotnet.
    private static IEnumerable<string> DotnetRoots()
    {
        var seen
            = new HashSet<string>(
                StringComparer.Ordinal);

        var envRoot
            = Environment.GetEnvironmentVariable(
                "DOTNET_ROOT");

        if (!string.IsNullOrEmpty(envRoot)
            && seen.Add(envRoot)
            && Directory.Exists(envRoot))
        {
            yield return envRoot;
        }

        var runtimeRoot
            = RuntimeBasedDotnetRoot();

        if (runtimeRoot is not null
            && seen.Add(runtimeRoot)
            && Directory.Exists(runtimeRoot))
        {
            yield return runtimeRoot;
        }

        var userHome
            = Environment.GetEnvironmentVariable("HOME") ?? Environment.GetEnvironmentVariable("USERPROFILE");

        if (userHome is null)
        {
            yield break;
        }

        var userRoot
            = Path.Combine(
                userHome,
                ".dotnet");

        if (seen.Add(userRoot)
            && Directory.Exists(userRoot))
        {
            yield return userRoot;
        }
    }

    private static string? RuntimeBasedDotnetRoot()
    {
        var runtimeDirectory
            = RuntimeEnvironment.GetRuntimeDirectory();

        var sharedVersion
            = Path.GetDirectoryName(
                runtimeDirectory
                    .TrimEnd(
                        Path.DirectorySeparatorChar));

        var shared
            = Path.GetDirectoryName(
                sharedVersion);

        return Path.GetDirectoryName(
            shared);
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
        var name
            = Path.GetFileName(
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
