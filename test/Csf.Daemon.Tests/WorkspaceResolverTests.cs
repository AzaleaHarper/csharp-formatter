using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pure-function tests for <see cref="WorkspaceResolver.WalkUp"/>. The walk-up
/// is the multi-workspace daemon's per-request workspace inference when no
/// explicit workspace hint is supplied (#207 M1). <c>WalkUp</c> is total
/// (daemon-default spec §4): every path resolves to a workspace root — a
/// <c>.sln</c>/<c>.slnx</c> ancestor, else a <c>.csproj</c> ancestor, else the
/// file's own directory — never null.
/// </summary>
public class WorkspaceResolverTests
    : IDisposable
{
    private readonly string _tempRoot;

    public WorkspaceResolverTests()
    {
        _tempRoot
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-resolver-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempRoot);
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        if (Directory
            .Exists(
                _tempRoot))
        {
            Directory
                .Delete(
                    _tempRoot,
                    recursive: true);
        }
    }

    [Fact]
    public void WalkUp_Finds_Sln_In_Parent()
    {
        var slnDir
            = MakeDir(
                "repo");

        Touch(
            slnDir,
            "All.sln");

        var srcDir
            = MakeDir(
                "repo/src");

        var filePath
            = Touch(
                srcDir,
                "MyClass.cs");

        Assert
            .Equal(
                slnDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    [Fact]
    public void WalkUp_Finds_Slnx_In_Parent()
    {
        var slnxDir
            = MakeDir(
                "repo");

        Touch(
            slnxDir,
            "All.slnx");

        var filePath
            = Touch(
                MakeDir(
                    "repo/src"),
                "MyClass.cs");

        Assert
            .Equal(
                slnxDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    [Fact]
    public void WalkUp_Never_Returns_Null_Walking_To_Filesystem_Root()
    {
        var noMarkerDir
            = MakeDir(
                "no-marker-here");

        var filePath
            = Touch(
                noMarkerDir,
                "X.cs");

        // The walk reaches the filesystem root without finding any marker; the
        // total contract guarantees a non-null result — the file's own directory.
        Assert
            .Equal(
                noMarkerDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    [Fact]
    public void WalkUp_Prefers_Csproj_Ancestor_Over_Bare_Directory_Fallback()
    {
        // The file's own directory (proj/src/deep) has no marker. A .csproj lives
        // two levels up. The .csproj ancestor must win over the bare-directory
        // fallback — the fallback is the LAST resort, not a competitor to .csproj.
        var projDir
            = MakeDir(
                "proj");

        Touch(
            projDir,
            "Foo.csproj");

        var filePath
            = Touch(
                MakeDir(
                    "proj/src/deep"),
                "MyClass.cs");

        Assert
            .Equal(
                projDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    [Fact]
    public void WalkUp_Prefers_Sln_Over_Csproj_When_Both_Exist_In_Ancestors()
    {
        // repo/All.sln (parent — should win)
        // repo/proj/Foo.csproj (closer but should lose)
        // repo/proj/src/MyClass.cs (the file)
        var slnDir
            = MakeDir(
                "repo");

        Touch(
            slnDir,
            "All.sln");

        var projDir
            = MakeDir(
                "repo/proj");

        Touch(
            projDir,
            "Foo.csproj");

        var filePath
            = Touch(
                MakeDir(
                    "repo/proj/src"),
                "MyClass.cs");

        Assert
            .Equal(
                slnDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    [Fact]
    public void WalkUp_Resolves_Nonexistent_Path_To_Its_Own_Directory()
    {
        var ghostDir
            = Path
                .Combine(
                    _tempRoot,
                    "does-not-exist");

        var nonexistent
            = Path
                .Combine(
                    ghostDir,
                    "ghost.cs");

        // No marker exists anywhere up-tree (nothing is even created on disk for
        // the leaf dir), so WalkUp falls back to the file's own directory rather
        // than returning null.
        Assert
            .Equal(
                ghostDir,
                WorkspaceResolver
                    .WalkUp(
                        nonexistent));
    }

    [Fact]
    public void WalkUp_Returns_Csproj_Directory_When_No_Solution_Anywhere()
    {
        var projDir
            = MakeDir(
                "proj");

        Touch(
            projDir,
            "Foo.csproj");

        var filePath
            = Touch(
                MakeDir(
                    "proj/src"),
                "MyClass.cs");

        Assert
            .Equal(
                projDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    [Fact]
    public void WalkUp_Returns_File_Own_Directory_When_No_Marker_Found()
    {
        var looseDir
            = MakeDir(
                "loose/dir/here");

        var filePath
            = Touch(
                looseDir,
                "MyClass.cs");

        // Totality fallback: no .sln/.slnx/.csproj anywhere up-tree → the file's
        // own directory is the resolved workspace root.
        Assert
            .Equal(
                looseDir,
                WorkspaceResolver
                    .WalkUp(
                        filePath));
    }

    private string MakeDir(
        string relativePath)
    {
        var directoryPath
            = Path
                .Combine(
                    _tempRoot,
                    relativePath);

        Directory
            .CreateDirectory(
                directoryPath);

        return directoryPath;
    }

    private static string Touch(
        string directoryPath,
        string fileName)
    {
        var filePath
            = Path
                .Combine(
                    directoryPath,
                    fileName);

        File
            .WriteAllText(
                filePath,
                "");

        return filePath;
    }
}
