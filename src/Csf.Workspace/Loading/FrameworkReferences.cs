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

    // The shared frameworks whose ref-packs ship annotated reference assemblies.
    // NETCore.App is listed FIRST: when an assembly appears in more than one pack
    // (AspNetCore.App layers atop NETCore.App), the BCL copy wins — matching the
    // real build, which resolves the lower framework's copy. Order is load-bearing
    // for SharedFrameworkAssembliesByName, so this is NOT alphabetized.
    private static readonly string[] SharedFrameworkNames =
    [
        "Microsoft.NETCore.App",
        "Microsoft.AspNetCore.App",
        "Microsoft.WindowsDesktop.App",
    ];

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
        HashSet<string> seen
            = new(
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

    /// <summary>
    /// Maps the simple assembly name (filename stem) of every reference assembly
    /// shipped by an INSTALLED shared-framework ref-pack
    /// (<c>Microsoft.NETCore.App</c>, <c>Microsoft.AspNetCore.App</c>,
    /// <c>Microsoft.WindowsDesktop.App</c>) at <paramref name="targetFramework"/> to
    /// that ref-pack DLL's full path. Keys are case-insensitive
    /// (<see cref="StringComparer.OrdinalIgnoreCase"/>). Returns an empty map for a
    /// null <see cref="TargetFramework.NetVersion"/> / non-<c>net{N}.{M}</c> moniker.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the lookup the loader uses to repair a fidelity gap: a NuGet package
    /// can ship an UNANNOTATED facade DLL — typically a <c>netstandard2.0</c>
    /// compatibility shim with no <c>NullableAttribute</c> — whose simple name
    /// overlaps an assembly that belongs to a shared framework the project does NOT
    /// list under <c>frameworkReferences</c>. For example a non-<c>.Web</c>
    /// <c>Microsoft.NET.Sdk</c> project that uses an ASP.NET Core type pulls
    /// <c>Microsoft.AspNetCore.Http.Features</c> in transitively as the oblivious
    /// package facade, so its nullable analysis under-reports (an <c>out byte[]</c>
    /// that the annotated ref-pack declares as <c>out byte[]?</c>). The real
    /// <c>dotnet build</c> resolves that assembly from the annotated
    /// <c>Microsoft.AspNetCore.App</c> shared framework instead. Swapping the facade
    /// for the value in this map restores that resolution.
    /// </para>
    /// <para>
    /// When an assembly is shipped by more than one pack (AspNetCore.App layers on
    /// top of NETCore.App), the FIRST pack in <see cref="SharedFrameworkNames"/>
    /// wins — NETCore.App is listed first, matching the build's lower-framework
    /// resolution. A pack that is not installed contributes nothing.
    /// </para>
    /// </remarks>
    public static IReadOnlyDictionary<string, string> SharedFrameworkAssembliesByName(
        TargetFramework targetFramework)
    {
        Dictionary<string, string> bySimpleName
            = new(
                StringComparer.OrdinalIgnoreCase);

        if (targetFramework
                .NetVersion is null)
        {
            return bySimpleName;
        }

        foreach (var sharedFrameworkName in SharedFrameworkNames)
        {
            foreach (var refAssembly in RefAssembliesFor(sharedFrameworkName, targetFramework))
            {
                // First pack wins on a duplicate simple name (NETCore.App is first),
                // so do not overwrite an assembly an earlier pack already supplied.
                bySimpleName
                    .TryAdd(
                        Path.GetFileNameWithoutExtension(
                            refAssembly),
                        refAssembly);
            }
        }

        return bySimpleName;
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
