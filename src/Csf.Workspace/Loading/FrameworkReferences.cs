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

    // The SDK reference pack carrying the netstandard2.1 facade. Lives under
    // <dotnetRoot>/packs/<this>/<ver>/ref/netstandard2.1, alongside the net{N} BCL packs.
    private const string NetStandardRefPackName
        = "NETStandard.Library.Ref";

    // No reference pack and no runtime to borrow from (a NativeAOT binary on a machine without a
    // .NET SDK): the project's types will not bind. Said once per run (RunScope.NotYetSaid), not
    // once per project, where it used to be silent (audit AOT3), and not once per process, where
    // a daemon's first client heard it and the rest did not.
    private const string NoBclSaidKey
        = "FrameworkReferences.NoBcl";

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
    /// The host's BCL reference assemblies: the installed <c>Microsoft.NETCore.App.Ref</c> pack
    /// for the running runtime's major version, else the newest installed one, else (JIT only)
    /// the runtime's own trusted-platform assemblies. The same list on both builds of csf: a
    /// NativeAOT binary has no trusted-platform assemblies, so until it read the ref pack it
    /// bound nothing for a file outside a project and formatted it differently from the JIT
    /// build (audit AOT1). Empty only where no .NET SDK or targeting pack is installed at all.
    /// </summary>
    public static IReadOnlyList<string> HostBclRefAssemblies(
        out bool fromTrustedPlatformAssemblies)
        => HostBclReferences(out fromTrustedPlatformAssemblies);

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
    /// The BCL ref-pack assemblies for <paramref name="targetFramework"/>, additionally
    /// reporting via <paramref name="referencesAreApproximate"/> whether they came from the host
    /// runtime's TPA fallback (an APPROXIMATE stand-in for the TFM's real reference facade)
    /// rather than a real annotated ref pack. The loader records this on the per-TFM
    /// <see cref="ProjectCompilation"/> so the nullable-sensitive removal rules can gate
    /// conservatively (spec § 6).
    /// </summary>
    /// <param name="netStandardPackageFolder">
    /// The restored <c>NETStandard.Library</c> package folder (from
    /// <see cref="AssetsFile.ResolvePackageFolder"/>), used to resolve the real
    /// <c>netstandard2.0</c> reference facade; <c>null</c> (the default) when the caller has no
    /// assets — netstandard2.0 then falls back to the host TPA (#250).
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
    /// The ref-pack assemblies for a specific shared-framework name (e.g.
    /// <c>Microsoft.AspNetCore.App</c>) at <paramref name="targetFramework"/>.
    /// Returns an empty list when the pack is not installed under any known
    /// dotnet root.
    /// </summary>
    public static IReadOnlyList<string> RefAssembliesFor(
        string frameworkReferenceName,
        TargetFramework targetFramework)
        => RefAssembliesFor(frameworkReferenceName, targetFramework, out _);

    /// <summary>
    /// The ref-pack assemblies for a specific shared-framework name at
    /// <paramref name="targetFramework"/>, additionally reporting via
    /// <paramref name="usedHostFallback"/> whether the result came from the host runtime's
    /// TPA fallback (the SDK ref pack was unavailable — a non-<c>net{N}.{M}</c> moniker, or a
    /// <c>net{N}.{M}</c> whose ref pack is not installed) rather than a real annotated ref pack.
    /// </summary>
    /// <remarks>
    /// The host-TPA fallback returns net11's fully-annotated BCL for a TFM whose true reference
    /// facade is different (e.g. <c>netstandard2.0</c>'s unannotated BCL), so the nullable
    /// annotations on the resulting compilation are APPROXIMATE — a lie csf cannot prove against.
    /// The nullable-sensitive removal rules read this signal (via
    /// <see cref="ProjectCompilation.ReferencesAreApproximate"/>) to gate conservatively
    /// (see the multi-TFM removal-safety floor, spec § 6). Reading the ACTUAL fallback here —
    /// rather than re-deriving from the moniker — keeps the signal correct if the fallback
    /// logic changes (e.g. <c>net99.9</c> parses as <c>net{N}.{M}</c> yet still falls back
    /// because no major-99 ref pack is installed).
    /// </remarks>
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
            // netstandard{N}.{M} has a real on-disk ref facade (ns2.1 in the SDK pack,
            // ns2.0 in the NETStandard.Library nuget package) — resolve it so the refs
            // carry the TFM's true (older, less-annotated) surface (#250). Anything else
            // (net48, a bogus moniker) has only the host-TPA approximation, and only the
            // BCL ref-pack name maps to it.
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
                    version.Major,
                    targetFramework.BaseMoniker,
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

        // Last-resort fallback for the BCL: the host's own BCL (the ref pack of the running
        // runtime, else the runtime's loaded assemblies). Useful for csf running outside a
        // full SDK install.
        return HostFallbackSayingOnce(
            frameworkReferenceName,
            targetFramework,
            out usedHostFallback);
    }

    // The real netstandard reference facade for a netstandard{N}.{M} moniker if one is on
    // disk, else the host-TPA fallback. Like the shared-framework packs, the netstandard
    // facade is a single BCL ref set — only the default (BCL) ref-pack name maps to it; any
    // other shared-framework name resolves to nothing on a netstandard moniker (deferred to
    // HostFallback, which yields an empty non-BCL set without flagging the fidelity signal).
    private static List<string> NetStandardReferencesOrHostFallback(
        string frameworkReferenceName,
        string? netStandardPackageFolder,
        TargetFramework targetFramework,
        out bool usedHostFallback)
    {
        if (frameworkReferenceName != DefaultRefPackName
            || targetFramework.NetStandardVersion is not { } netStandardVersion)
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

    // The host-BCL fallback, saying once per run when it yields nothing for the BCL.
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

    // The host's BCL for the BCL ref-pack name, else an empty list (a non-BCL shared framework
    // has no host equivalent — and is not part of the BCL fidelity signal: an absent additional
    // shared-framework pack is a plain resolution shortfall the loader already records via
    // AllResolved). usedHostFallback is true exactly when this BCL fallback BRANCH is taken —
    // i.e. csf could not resolve the TFM's own ref pack and resorted to the host's BCL (a
    // netstandard*/net4x moniker, or a net{N}.{M} whose ref pack is absent): that BCL is a
    // different TFM's, so the references are APPROXIMATE whatever it binds, and the
    // nullable-sensitive removal rules gate on the signal (spec § 6 host-fallback floor).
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

    // The ref directory of the host's BCL pack: the first root that has a pack for the running
    // major wins (a NativeAOT binary reports the major it was published against), else the
    // first root that has any pack, its newest major. Within a root the newest patch wins, as
    // for a project's TFM.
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
                directory =>
                    (
                        Version: ParsedVersion(
                            directory),
                        Directory: directory))
            .Where(candidate => candidate.Version is not null)
            .OrderByDescending(candidate => candidate.Version)
            .Select(
                candidate =>
                    Path
                        .Combine(
                            candidate.Directory,
                            "ref",
                            $"net{candidate.Version!.Major}.0"))
            .FirstOrDefault(
                ContainsRefDlls);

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
                path =>
                    path
                        .EndsWith(
                            ".dll",
                            StringComparison.OrdinalIgnoreCase)
                    && File
                        .Exists(
                            path))
            .ToList();
    }

    // The on-disk ref directory for a netstandard version, or null when it is not installed:
    //   - netstandard2.1 ships as an SDK reference pack at
    //     <dotnetRoot>/packs/NETStandard.Library.Ref/<ver>/ref/netstandard2.1 — probed exactly
    //     like the net{N} ref pack (DotnetRoots + NewestRefDirectory).
    //   - netstandard2.0's facade is the NETStandard.Library nuget package the loader resolved
    //     and handed in as netStandardPackageFolder; its refs are at build/netstandard2.0/ref.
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
                    netStandardVersion.Major,
                    targetFramework.BaseMoniker,
                    refPackRoot);

            if (refDirectory is not null)
            {
                return refDirectory;
            }
        }

        return null;
    }

    // Every dotnet root to probe, in priority order (DotnetInstallation): the explicit env-var,
    // the running runtime's root, the root of the dotnet on PATH, the user-local root, the
    // distributions' usual folders. Real installations frequently split between them — e.g. the
    // SDK in /usr/share/dotnet but ref packs for newer frameworks (AspNetCore.App) under ~/.dotnet.
    private static IEnumerable<string> DotnetRoots()
        => DotnetInstallation.Roots();

    private static string? NewestRefDirectory(
        int major,
        string moniker,
        string refPackRoot)
        => Directory
            .EnumerateDirectories(
                refPackRoot)
            .Where(directory => MatchesMajor(major, directory))
            .OrderByDescending(
                directory =>
                    ParsedVersion(
                        directory)
                    ?? new Version(
                        0,
                        0))
            .Select(directory => Path.Combine(directory, "ref", moniker))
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

    // Every *.dll under refDirectory, sorted StringComparer.Ordinal. Directory.EnumerateFiles
    // returns filesystem order, which varies between runs; an unstable reference ORDER makes
    // Roslyn resolve some ambiguous symbols differently from one run to the next, flipping a
    // semantic rewriter's output (a non-deterministic format — see the workspace correctness
    // notes). A deterministic order keeps the formatter idempotent.
    // Whether a candidate ref directory exists AND holds at least one *.dll. An existing-but-empty
    // ref dir (a half-extracted pack/package) must NOT count as a resolved BCL set: treating it as
    // "found" would set usedHostFallback = false and flip the #151 §6 host-fallback gate OFF
    // against an INCOMPLETE model — worse than the complete host TPA. Empty → not found → the
    // caller falls through to the host TPA (usedHostFallback = true), per csf's positive-proof floor.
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
            foreach (var refAssembly in RefAssembliesFor(
                    sharedFrameworkName,
                    targetFramework))
            {
                // First pack wins on a duplicate simple name (NETCore.App is first),
                // so do not overwrite an assembly an earlier pack already supplied.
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
