namespace Csf.Workspace.Loading;

/// <summary>
/// Resolves the shared-framework reference assemblies for a target framework. They are
/// not in <c>project.assets.json</c>'s <c>targets</c> (the SDK ships them, not NuGet) but
/// under <c>packs/&lt;Name&gt;.Ref/&lt;version&gt;/ref/&lt;tfm&gt;</c> of a dotnet root.
/// </summary>
public static class FrameworkReferences
{
    private const string DefaultRefPackName
        = "Microsoft.NETCore.App";

    private const string NetStandardRefPackName
        = "NETStandard.Library.Ref";

    // Said once per run, not per process: a daemon's first client heard it and the rest did not.
    private const string NoBclSaidKey
        = "FrameworkReferences.NoBcl";

    private const string RefPackSuffix
        = ".Ref";

    // Not alphabetised: NETCore.App first, so that an assembly in two packs resolves to the
    // BCL copy, as in the real build (SharedFrameworkAssembliesByName).
    private static readonly string[] SharedFrameworkNames =
    [
        "Microsoft.NETCore.App",
        "Microsoft.AspNetCore.App",
        "Microsoft.WindowsDesktop.App",
    ];

    /// <summary>
    /// The host's BCL reference assemblies: the installed <c>Microsoft.NETCore.App.Ref</c> pack
    /// for the running major, else the newest installed, else the runtime's trusted-platform
    /// assemblies. The ref pack comes first so that a NativeAOT binary, which has no
    /// trusted-platform assemblies, binds the same as the JIT build.
    /// </summary>
    public static IReadOnlyList<string> HostBclRefAssemblies(
        out bool fromTrustedPlatformAssemblies)
        => HostBclReferences(
            out fromTrustedPlatformAssemblies);

    /// <summary>The BCL ref-pack assemblies for <paramref name="targetFramework"/>.</summary>
    public static IReadOnlyList<string> RefAssemblies(
        TargetFramework targetFramework)
        => RefAssembliesFor(
            DefaultRefPackName,
            targetFramework);

    /// <summary>
    /// The BCL ref-pack assemblies for <paramref name="targetFramework"/>;
    /// <paramref name="referencesAreApproximate"/> when they are the host's BCL standing in
    /// for the framework's own, which the nullable-sensitive rules must not trust.
    /// </summary>
    /// <param name="netStandardPackageFolder">
    /// The restored <c>NETStandard.Library</c> package, which holds the <c>netstandard2.0</c>
    /// facade; without it netstandard2.0 falls back to the host's BCL.
    /// </param>
    public static IReadOnlyList<string> RefAssemblies(
        out bool referencesAreApproximate,
        TargetFramework targetFramework,
        string? netStandardPackageFolder = null)
        => RefAssembliesFor(
            DefaultRefPackName,
            targetFramework,
            out referencesAreApproximate,
            netStandardPackageFolder);

    /// <summary>
    /// The ref-pack assemblies of a shared framework (<c>Microsoft.AspNetCore.App</c>, say)
    /// at <paramref name="targetFramework"/>; empty when no dotnet root has the pack.
    /// </summary>
    public static IReadOnlyList<string> RefAssembliesFor(
        string frameworkReferenceName,
        TargetFramework targetFramework)
        => RefAssembliesFor(
            frameworkReferenceName,
            targetFramework,
            out _);

    /// <summary>
    /// The ref-pack assemblies of a shared framework at <paramref name="targetFramework"/>;
    /// <paramref name="usedHostFallback"/> when the pack was not found and the host's BCL
    /// stands in. The host's BCL carries another framework's nullable annotations, so
    /// <see cref="ProjectCompilation.ReferencesAreApproximate"/> is read from this flag,
    /// which records what happened, rather than derived from the moniker.
    /// </summary>
    public static IReadOnlyList<string> RefAssembliesFor(
        string frameworkReferenceName,
        TargetFramework targetFramework,
        out bool usedHostFallback,
        string? netStandardPackageFolder = null)
    {
        var version
            = targetFramework
                .NetVersion;

        if (version is null)
        {
            // netstandard has a facade on disk, which carries its own, older surface;
            // anything else (net48, a bogus moniker) has only the host's BCL.
            return NetStandardReferencesOrHostFallback(
                frameworkReferenceName,
                netStandardPackageFolder,
                targetFramework,
                out usedHostFallback);
        }

        var refPackName
            = $"{frameworkReferenceName}{RefPackSuffix}";

        foreach (var dotnetRoot in DotnetRoots())
        {
            var refPackRoot
                = Path
                    .Combine(
                        dotnetRoot,
                        "packs",
                        refPackName);

            if (!Directory
                .Exists(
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

            usedHostFallback
                = false;

            return SortedDlls(
                refDirectory);
        }

        return HostFallbackSayingOnce(
            frameworkReferenceName,
            targetFramework,
            out usedHostFallback);
    }

    // Only the BCL has a netstandard facade; another shared framework resolves to nothing on
    // a netstandard moniker.
    private static List<string> NetStandardReferencesOrHostFallback(
        string frameworkReferenceName,
        string? netStandardPackageFolder,
        TargetFramework targetFramework,
        out bool usedHostFallback)
    {
        if (frameworkReferenceName != DefaultRefPackName
            || targetFramework
                .NetStandardVersion is not { } netStandardVersion)
        {
            return HostFallbackSayingOnce(
                frameworkReferenceName,
                targetFramework,
                out usedHostFallback);
        }

        var refDirectory
            = NetStandardRefDirectory(
                netStandardPackageFolder,
                netStandardVersion,
                targetFramework);

        if (refDirectory is null)
        {
            return HostFallbackSayingOnce(
                frameworkReferenceName,
                targetFramework,
                out usedHostFallback);
        }

        usedHostFallback
            = false;

        return SortedDlls(
            refDirectory);
    }

    private static List<string> HostFallbackSayingOnce(
        string frameworkReferenceName,
        TargetFramework targetFramework,
        out bool usedHostFallback)
        => SayingOnceWhenEmpty(
            HostFallback(
                frameworkReferenceName,
                out usedHostFallback),
            frameworkReferenceName,
            targetFramework);

    private static List<string> SayingOnceWhenEmpty(
        List<string> references,
        string frameworkReferenceName,
        TargetFramework targetFramework)
    {
        if (references.Count == 0
            && frameworkReferenceName == DefaultRefPackName
            && RunScope
                .NotYetSaid(
                    NoBclSaidKey))
        {
            Console
                .Error
                .WriteLine(
                    $"csf: no .NET reference assemblies were found for {targetFramework.BaseMoniker} under any dotnet root (set DOTNET_ROOT, or put dotnet on PATH): the project's types do not bind, and the type-aware rules stay off");
        }

        return references;
    }

    // A missing non-BCL pack is not a fallback: the loader records it as an unresolved
    // reference, and the host has no equivalent to borrow.
    private static List<string> HostFallback(
        string frameworkReferenceName,
        out bool usedHostFallback)
    {
        if (frameworkReferenceName != DefaultRefPackName)
        {
            usedHostFallback
                = false;

            return [];
        }

        usedHostFallback
            = true;

        return HostBclReferences(
            out _);
    }

    private static List<string> HostBclReferences(
        out bool fromTrustedPlatformAssemblies)
    {
        if (HostBclRefDirectory() is { } refDirectory)
        {
            fromTrustedPlatformAssemblies
                = false;

            return SortedDlls(
                refDirectory);
        }

        fromTrustedPlatformAssemblies
            = true;

        return TrustedPlatformAssemblies();
    }

    // The first root with a pack for the running major (a NativeAOT binary reports the major
    // it was published against), else the first root with any pack, its newest major.
    private static string? HostBclRefDirectory()
    {
        var refPackName
            = $"{DefaultRefPackName}{RefPackSuffix}";

        var runningMajor
            = Environment
                .Version
                .Major;

        string? newestAnywhere
            = null;

        foreach (var dotnetRoot in DotnetRoots())
        {
            var refPackRoot
                = Path
                    .Combine(
                        dotnetRoot,
                        "packs",
                        refPackName);

            if (!Directory
                .Exists(
                    refPackRoot))
            {
                continue;
            }

            if (NewestRefDirectory(
                    runningMajor,
                    $"net{runningMajor}.0",
                    refPackRoot) is { } running)
            {
                return running;
            }

            newestAnywhere
                ??= NewestRefDirectoryOfAnyMajor(
                    refPackRoot);
        }

        return newestAnywhere;
    }

    private static string? NewestRefDirectoryOfAnyMajor(
        string refPackRoot)
        => Directory
            .EnumerateDirectories(
                refPackRoot)
            .Select(
                directory => (
                    Version: ParsedVersion(
                        directory),
                    Directory: directory))
            .Where(
                candidate => candidate
                    .Version is not null)
            .OrderByDescending(
                candidate => candidate
                    .Version)
            .Select(
                candidate => Path
                    .Combine(
                        candidate
                            .Directory,
                        "ref",
                        $"net{candidate.Version!.Major}.0"))
            .FirstOrDefault(
                ContainsRefDlls);

    // Ordinal order: Directory.EnumerateFiles returns filesystem order, which varies between
    // runs, and Roslyn resolves some ambiguous symbols by reference order, so an unstable
    // order flipped a semantic rewriter's output from one run to the next.
    private static List<string> SortedDlls(
        string refDirectory)
        => Directory
            .EnumerateFiles(
                refDirectory,
                "*.dll")
            .OrderBy(
                path => path,
                StringComparer.Ordinal)
            .ToList();

    private static List<string> TrustedPlatformAssemblies()
    {
        if (AppContext
                .GetData(
                    "TRUSTED_PLATFORM_ASSEMBLIES") is not string trustedPlatformAssemblies)
        {
            return [];
        }

        return trustedPlatformAssemblies
            .Split(
                Path.PathSeparator,
                StringSplitOptions.RemoveEmptyEntries)
            .Where(
                path => path
                    .EndsWith(
                        ".dll",
                        StringComparison.OrdinalIgnoreCase)
                    && File
                        .Exists(
                            path))
            .ToList();
    }

    // netstandard2.1 ships as an SDK reference pack; netstandard2.0's facade is in the
    // NETStandard.Library package, under build/netstandard2.0/ref.
    private static string? NetStandardRefDirectory(
        string? netStandardPackageFolder,
        Version netStandardVersion,
        TargetFramework targetFramework)
    {
        if (netStandardVersion == new Version(2, 1))
        {
            return NetStandard21SdkPackRefDirectory(
                netStandardVersion,
                targetFramework);
        }

        if (netStandardVersion == new Version(2, 0)
            && netStandardPackageFolder is not null)
        {
            return NetStandard20PackageRefDirectory(
                netStandardPackageFolder);
        }

        return null;
    }

    private static string? NetStandard21SdkPackRefDirectory(
        Version netStandardVersion,
        TargetFramework targetFramework)
    {
        foreach (var dotnetRoot in DotnetRoots())
        {
            var refPackRoot
                = Path
                    .Combine(
                        dotnetRoot,
                        "packs",
                        NetStandardRefPackName);

            if (!Directory
                .Exists(
                    refPackRoot))
            {
                continue;
            }

            var refDirectory
                = NewestRefDirectory(
                    netStandardVersion
                        .Major,
                    targetFramework
                        .BaseMoniker,
                    refPackRoot);

            if (refDirectory is not null)
            {
                return refDirectory;
            }
        }

        return null;
    }

    // Every root, not the first: an installation is often split, with the SDK in
    // /usr/share/dotnet and the ref packs of a newer framework under ~/.dotnet.
    private static IEnumerable<string> DotnetRoots()
        => DotnetInstallation.Roots();

    private static string? NewestRefDirectory(
        int major,
        string moniker,
        string refPackRoot)
        => Directory
            .EnumerateDirectories(
                refPackRoot)
            .Where(
                directory => MatchesMajor(
                    major,
                    directory))
            .OrderByDescending(
                directory => ParsedVersion(
                    directory)
                    ?? new Version(
                        0,
                        0))
            .Select(
                directory => Path
                    .Combine(
                        directory,
                        "ref",
                        moniker))
            .FirstOrDefault(
                ContainsRefDlls);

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
            = Path
                .GetFileName(
                    versionDirectory);

        return Version
            .TryParse(
                name,
                out var version)
            ? version
            : null;
    }

    private static string? NetStandard20PackageRefDirectory(
        string netStandardPackageFolder)
    {
        var refDirectory
            = Path
                .Combine(
                    netStandardPackageFolder,
                    "build",
                    "netstandard2.0",
                    "ref");

        return ContainsRefDlls(
            refDirectory)
            ? refDirectory
            : null;
    }

    // An existing but empty directory (a half-extracted pack) must not count as found: it
    // would clear usedHostFallback against an incomplete set of references, which is worse
    // than the host's complete BCL.
    private static bool ContainsRefDlls(
        string directory)
        => Directory
            .Exists(
                directory)
            && Directory
                .EnumerateFiles(
                    directory,
                    "*.dll")
                .Any();

    /// <summary>
    /// The full path of every assembly of an installed shared-framework pack at
    /// <paramref name="targetFramework"/>, by simple name (case ignored); empty for a
    /// moniker that is not <c>net{N}.{M}</c>. The loader swaps in these paths for a NuGet
    /// package's unannotated facade of the same name (a <c>netstandard2.0</c> shim pulled in
    /// transitively), as the real build resolves the shared framework's annotated copy.
    /// </summary>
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
            foreach (var refAssembly in RefAssembliesFor(
                sharedFrameworkName,
                targetFramework))
            {
                bySimpleName
                    .TryAdd(
                        Path
                            .GetFileNameWithoutExtension(
                                refAssembly),
                        refAssembly);
            }
        }

        return bySimpleName;
    }
}
