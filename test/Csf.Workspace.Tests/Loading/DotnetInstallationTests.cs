using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Pins the dotnet-root probe both builds of csf share: a NativeAOT binary has no runtime root,
/// so without the roots below it found no reference pack on a machine with no
/// <c>DOTNET_ROOT</c> and no <c>~/.dotnet</c>, and skipped the project rules in silence (audit
/// AOT3). The layouts are laid out on disk so that symbolic links resolve as they do for a real
/// <c>/usr/bin/dotnet</c>.
/// </summary>
public sealed class DotnetInstallationTests
    : IDisposable
{
    private readonly string _folder
        = Directory
            .CreateTempSubdirectory(
                "csf-dotnet-roots-")
            .FullName;

    public void Dispose()
        => Directory
            .Delete(
                _folder,
                recursive: true);

    [Fact]
    public void LooksLikeRoot_Accepts_Packs_Or_Shared_Or_The_Executable_Only()
    {
        Assert
            .True(
                DotnetInstallation
                    .LooksLikeRoot(
                        Installation(
                            "with-executable")));

        var packsOnly
            = Path
                .Combine(
                    _folder,
                    "packs-only");

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        packsOnly,
                        "packs"));

        Assert
            .True(
                DotnetInstallation
                    .LooksLikeRoot(
                        packsOnly));

        var empty
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            _folder,
                            "empty"))
                .FullName;

        Assert
            .False(
                DotnetInstallation
                    .LooksLikeRoot(
                        empty));
    }

    [Fact]
    public void Roots_Come_In_Priority_Order_Without_Duplicates()
    {
        var explicitRoot
            = Installation(
                "explicit");

        var runtimeRoot
            = Installation(
                "runtime");

        var userHome
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            _folder,
                            "home"))
                .FullName;

        var userRoot
            = Installation(
                Path
                    .Combine(
                        "home",
                        ".dotnet"));

        var standardRoot
            = Installation(
                "standard");

        var roots
            = DotnetInstallation
                .Roots(
                    explicitRoot,
                    runtimeRoot,
                    path: PathWith(
                        runtimeRoot),
                    userHome,
                    [
                        standardRoot,
                        explicitRoot
                    ],
                    DotnetInstallation.LooksLikeRoot)
                .ToList();

        // The runtime root and the dotnet on PATH are one installation here, as on a JIT host;
        // the standard list repeats the explicit root: each appears once, in priority order.
        Assert
            .Equal(
                [
                    explicitRoot,
                    runtimeRoot,
                    userRoot,
                    standardRoot
                ],
                roots);
    }

    private static string PathWith(
        string folder)
        => string
            .Join(
                Path.PathSeparator,
                Path
                    .Combine(
                        folder,
                        "no-such-sub"),
                folder);

    [Fact]
    public void Roots_Follow_The_Dotnet_On_Path_Through_Its_Link_To_The_Installation()
    {
        // A NativeAOT binary: no DOTNET_ROOT, no runtime root, no ~/.dotnet. The distribution
        // puts /usr/bin/dotnet -> /usr/share/dotnet/dotnet on PATH; the installation is the root.
        var installation
            = Installation(
                "share-dotnet");

        var binFolder
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            _folder,
                            "bin"))
                .FullName;

        File
            .CreateSymbolicLink(
                Path
                    .Combine(
                        binFolder,
                        "dotnet"),
                Path
                    .Combine(
                        installation,
                        "dotnet"));

        var roots
            = DotnetInstallation
                .Roots(
                    dotnetRoot: null,
                    runtimeRoot: null,
                    path: binFolder,
                    userHome: Path
                        .Combine(
                            _folder,
                            "no-such-home"),
                    standardRoots: [],
                    DotnetInstallation.LooksLikeRoot)
                .ToList();

        Assert
            .Equal(
                [
                    installation
                ],
                roots);
    }

    [Fact]
    public void Roots_Skip_A_Runtime_Root_That_Is_No_Installation()
    {
        // Walking three levels up from a NativeAOT binary's own folder lands on some unrelated
        // folder: it exists, yet it is no installation, so it is not a root.
        var unrelated
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            _folder,
                            "unrelated"))
                .FullName;

        var standardRoot
            = Installation(
                "standard");

        var roots
            = DotnetInstallation
                .Roots(
                    dotnetRoot: null,
                    runtimeRoot: unrelated,
                    path: null,
                    userHome: null,
                    standardRoots: [
                        standardRoot,
                        Path
                            .Combine(
                                _folder,
                                "absent")
                    ],
                    DotnetInstallation.LooksLikeRoot)
                .ToList();

        Assert
            .Equal(
                [
                    standardRoot
                ],
                roots);
    }

    // A folder that is an installation: it holds the dotnet executable (an empty file here).
    private string Installation(
        string relativePath)
    {
        var root
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            _folder,
                            relativePath))
                .FullName;

        File
            .WriteAllText(
                Path
                    .Combine(
                        root,
                        OperatingSystem.IsWindows()
                            ? "dotnet.exe"
                            : "dotnet"),
                string.Empty);

        return root;
    }

    [Fact]
    public void The_Real_Probe_Finds_The_Installation_That_Runs_The_Tests()
    {
        // The JIT host's runtime root is an installation with a shared folder; the probe must
        // list it (it is where the reference packs the tests bind against live).
        Assert
            .Contains(
                DotnetInstallation.Roots(),
                root =>
                    Directory
                        .Exists(
                            Path
                                .Combine(
                                    root,
                                    "shared")));
    }
}
