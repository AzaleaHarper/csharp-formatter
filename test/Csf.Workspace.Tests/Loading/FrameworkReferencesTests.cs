using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class FrameworkReferencesTests
{
    [Fact]
    public void HostBclRefAssemblies_Come_From_The_Running_Majors_Reference_Pack()
    {
        var refAssemblies
            = FrameworkReferences
                .HostBclRefAssemblies(
                    out var fromTrustedPlatformAssemblies);

        Assert
            .False(
                fromTrustedPlatformAssemblies);

        Assert
            .NotEmpty(
                refAssemblies);

        var expectedSegment
            = Path
                .Combine(
                    "Microsoft.NETCore.App.Ref",
                    string.Empty);

        var runningMoniker
            = $"net{Environment.Version.Major}.0";

        Assert
            .All(
                refAssemblies,
                path =>
                    {
                        Assert
                            .Contains(
                                expectedSegment,
                                path);

                        Assert
                            .Contains(
                                Path
                                    .Combine(
                                        "ref",
                                        runningMoniker),
                                path);
                    });

        Assert
            .Equal(
                refAssemblies
                    .OrderBy(
                        path => path,
                        StringComparer.Ordinal),
                refAssemblies);
    }

    [Fact]
    public void RefAssemblies_Falls_Back_To_The_Host_Bcl_For_An_Unknown_Tfm()
    {
        var refAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    new TargetFramework(
                        "net99.9"));

        Assert
            .NotEmpty(
                refAssemblies);

        // The fallback is the host's reference pack, the same list the NativeAOT binary reads;
        // the runtime's loaded assemblies were the fallback before and are empty under NativeAOT
        // (audit AOT2: a project whose own ref pack is absent bound nothing there).
        Assert
            .Equal(
                FrameworkReferences
                    .HostBclRefAssemblies(
                        out _),
                refAssemblies);
    }

    [Fact]
    public void RefAssemblies_Falls_Back_When_The_NetStandard20_Package_Folder_Is_Null()
    {
        // netstandard2.0 with no package folder handed in has no on-disk ref facade to
        // probe, so resolution falls through to the host TPA — approximate, as before #250.
        FrameworkReferences
            .RefAssemblies(
                out var referencesAreApproximate,
                new TargetFramework(
                    "netstandard2.0"),
                netStandardPackageFolder: null);

        Assert
            .True(
                referencesAreApproximate);
    }

    [Fact]
    public void RefAssemblies_Reports_Accurate_For_The_Running_Net_Ref_Pack()
    {
        // The running TFM resolves a real annotated ref pack on disk, so the references are
        // ACCURATE and the floor must NOT fire — RedundantNullForgiving keeps its full fold.
        FrameworkReferences
            .RefAssemblies(
                out var referencesAreApproximate,
                new TargetFramework(
                    "net11.0"));

        Assert
            .False(
                referencesAreApproximate);
    }

    [Fact]
    public void RefAssemblies_Reports_Approximate_For_A_NetN_Whose_Ref_Pack_Is_Absent()
    {
        // net99.9 parses as net{N}.{M} yet no major-99 ref pack is installed, so resolution
        // STILL falls back to the host TPA. Reading the ACTUAL fallback (not re-deriving from the
        // moniker) is what makes the signal correct here — a moniker-only check would wrongly call
        // this accurate.
        var refAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    out var referencesAreApproximate,
                    new TargetFramework(
                        "net99.9"));

        Assert
            .NotEmpty(
                refAssemblies);

        Assert
            .True(
                referencesAreApproximate);
    }

    [Fact]
    public void RefAssemblies_Reports_Approximate_For_A_Non_NetN_Moniker()
    {
        // netstandard2.0's true reference facade is SDK-injected and absent from disk, so csf
        // falls back to the host runtime's TPA (net11's annotated BCL) — an APPROXIMATE stand-in.
        // The signal must report that fallback so the nullable-sensitive removal rules gate
        // conservatively (the host-fallback floor).
        var refAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    out var referencesAreApproximate,
                    new TargetFramework(
                        "netstandard2.0"));

        Assert
            .NotEmpty(
                refAssemblies);

        Assert
            .True(
                referencesAreApproximate);
    }

    [Fact]
    public void RefAssemblies_Resolves_NetStandard20_From_The_Package_Folder()
    {
        // The real (unannotated) netstandard2.0 facade lives in the NETStandard.Library
        // nuget package; the loader hands its folder in. Resolved → not approximate. The
        // package is a transitive dep of every netstandard2.0 project, so it is in the
        // nuget cache on any machine that has restored one (it is here — see the loader
        // wire-through in slice 2).
        var netStandardPackageFolder
            = NetStandardLibraryPackageFolder();

        Assert
            .NotNull(
                netStandardPackageFolder);

        var refAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    out var referencesAreApproximate,
                    new TargetFramework(
                        "netstandard2.0"),
                    netStandardPackageFolder);

        Assert
            .NotEmpty(
                refAssemblies);

        Assert
            .False(
                referencesAreApproximate);

        Assert
            .Contains(
                refAssemblies,
                path => Path.GetFileName(path) == "netstandard.dll");
    }

    // Locate the real NETStandard.Library 2.0.x package the loader will resolve via the
    // assets — NUGET_PACKAGES env, else ~/.nuget/packages — taking the newest 2.0.x present.
    private static string? NetStandardLibraryPackageFolder()
    {
        var nugetPackagesRoot
            = NugetPackagesRoot();

        if (nugetPackagesRoot is null)
        {
            return null;
        }

        var packageRoot
            = Path
                .Combine(
                    nugetPackagesRoot,
                    "netstandard.library");

        if (!Directory
            .Exists(
                packageRoot))
        {
            return null;
        }

        return Directory
            .EnumerateDirectories(
                packageRoot)
            .Where(
                directory => Path
                    .GetFileName(
                        directory)
                    .StartsWith(
                        "2.0",
                        StringComparison.Ordinal))
            .OrderByDescending(
                directory => directory,
                StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static string? NugetPackagesRoot()
    {
        var nugetPackagesEnvironmentVariable
            = Environment
                .GetEnvironmentVariable(
                    "NUGET_PACKAGES");

        if (!string
            .IsNullOrEmpty(
                nugetPackagesEnvironmentVariable))
        {
            return nugetPackagesEnvironmentVariable;
        }

        var userProfile
            = Environment
                .GetFolderPath(
                    Environment
                        .SpecialFolder
                        .UserProfile);

        if (string
            .IsNullOrEmpty(
                userProfile))
        {
            return null;
        }

        return Path
            .Combine(
                userProfile,
                ".nuget",
                "packages");
    }

    [Fact]
    public void RefAssemblies_Resolves_NetStandard21_From_The_Sdk_Pack()
    {
        // netstandard2.1's real ref facade ships as an SDK reference pack
        // (packs/NETStandard.Library.Ref/<ver>/ref/netstandard2.1), probed exactly like the
        // net{N} ref pack. Resolved → not approximate.
        var refAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    out var referencesAreApproximate,
                    new TargetFramework(
                        "netstandard2.1"));

        Assert
            .NotEmpty(
                refAssemblies);

        Assert
            .False(
                referencesAreApproximate);

        Assert
            .Contains(
                refAssemblies,
                path => Path.GetFileName(path) == "netstandard.dll");
    }

    [Fact]
    public void RefAssemblies_Yields_A_Non_Empty_Bcl_Set_For_The_Running_Tfm()
    {
        var refAssemblies
            = FrameworkReferences
                .RefAssemblies(
                    new TargetFramework(
                        "net9.0"));

        Assert
            .NotEmpty(
                refAssemblies);

        Assert
            .All(
                refAssemblies,
                path => Assert
                    .EndsWith(
                        ".dll",
                        path));
    }
}
