using Xunit;

namespace Csf.Cli.Tests;

public class FileDiscoveryTests
    : IDisposable
{
    private readonly string _tempDir;

    public FileDiscoveryTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-test-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempDir);
    }

    [Fact]
    public void Directory_Walked_Recursively()
    {
        var sub
            = Path.Combine(
                _tempDir,
                "sub",
                "deep");

        Directory.CreateDirectory(
            sub);

        var a
            = Path.Combine(
                _tempDir,
                "A.cs");

        var b
            = Path.Combine(
                sub,
                "B.cs");

        File.WriteAllText(
            a,
            "");

        File.WriteAllText(
            b,
            "");

        var result
            = FileDiscovery
                .Discover(
                    [
                        _tempDir
                    ])
                .ToList();

        Assert.Equal(
            2,
            result
                .Count);

        Assert.Contains(
            Path.GetFullPath(
                a),
            result);

        Assert.Contains(
            Path.GetFullPath(
                b),
            result);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(
                _tempDir,
                recursive: true);
        }

        GC.SuppressFinalize(
            this);
    }

    [Fact]
    public void Empty_Path_List_Yields_Nothing()
    {
        var result
            = FileDiscovery
                .Discover(
                    [])
                .ToList();

        Assert.Empty(
            result);
    }

    [Fact]
    public void Missing_Path_Throws()
    {
        Assert.Throws<FileNotFoundException>(
            () =>
                FileDiscovery
                    .Discover(
                        [
                            "/nonexistent/path"
                        ])
                    .ToList());
    }

    [Fact]
    public void Non_Cs_File_Is_Skipped()
    {
        var path
            = Path.Combine(
                _tempDir,
                "X.txt");

        File.WriteAllText(
            path,
            "");

        var result
            = FileDiscovery
                .Discover(
                    [
                        path
                    ])
                .ToList();

        Assert.Empty(
            result);
    }

    [Fact]
    public void Single_Cs_File_Returned()
    {
        var path
            = Path.Combine(
                _tempDir,
                "X.cs");

        File.WriteAllText(
            path,
            "");

        var result
            = FileDiscovery
                .Discover(
                    [
                        path
                    ])
                .ToList();

        Assert.Single(
            result);

        Assert.Equal(
            Path.GetFullPath(
                path),
            result[0]);
    }
}
