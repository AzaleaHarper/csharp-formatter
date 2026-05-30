using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pure-function tests for <see cref="WorkspaceResolver.WalkUp"/>. The walk-up
/// is the multi-workspace daemon's per-request workspace inference when no
/// explicit workspace hint is supplied (#207 M1).
/// </summary>
public class WorkspaceResolverTests
    : IDisposable
{
    private readonly string _tempRoot;

    public WorkspaceResolverTests()
    {
        _tempRoot
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-resolver-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempRoot);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(
            this);

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(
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

        Assert.Equal(
            slnDir,
            WorkspaceResolver.WalkUp(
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

        Assert.Equal(
            slnxDir,
            WorkspaceResolver.WalkUp(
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

        Assert.Equal(
            slnDir,
            WorkspaceResolver.WalkUp(
                filePath));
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

        Assert.Equal(
            projDir,
            WorkspaceResolver.WalkUp(
                filePath));
    }

    [Fact]
    public void WalkUp_Returns_Null_When_No_Marker_Found()
    {
        var filePath
            = Touch(
                MakeDir(
                    "loose/dir/here"),
                "MyClass.cs");

        Assert.Null(
            WorkspaceResolver.WalkUp(
                filePath));
    }

    [Fact]
    public void WalkUp_Handles_Nonexistent_Path_Gracefully()
    {
        var nonexistent
            = Path.Combine(
                _tempRoot,
                "does-not-exist",
                "ghost.cs");

        Assert.Null(
            WorkspaceResolver.WalkUp(
                nonexistent));
    }

    [Fact]
    public void WalkUp_Stops_At_Filesystem_Root()
    {
        var filePath
            = Touch(
                MakeDir(
                    "no-marker-here"),
                "X.cs");

        Assert.Null(
            WorkspaceResolver.WalkUp(
                filePath));
    }

    private string MakeDir(
        string relativePath)
    {
        var directoryPath
            = Path.Combine(
                _tempRoot,
                relativePath);

        Directory.CreateDirectory(
            directoryPath);

        return directoryPath;
    }

    private static string Touch(
        string directoryPath,
        string fileName)
    {
        var filePath
            = Path.Combine(
                directoryPath,
                fileName);

        File.WriteAllText(
            filePath,
            "");

        return filePath;
    }
}
