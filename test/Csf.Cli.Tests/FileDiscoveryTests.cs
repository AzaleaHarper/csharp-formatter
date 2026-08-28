using Xunit;

namespace Csf.Cli.Tests;

public class FileDiscoveryTests
    : IDisposable
{
    private readonly string _tempDir;

    public FileDiscoveryTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-test-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);
    }

    // Feature #150 read-only guard: csf reads pre-emitted source-generated files
    // (obj/<cfg>/<tfm>/generated/**/*.cs) into the compilation as semantic context, but
    // they must never enter the format/write set. FileDiscovery excludes obj/ entirely,
    // so a generated file is dropped from a recursive directory walk.
    [Fact]
    public void Directory_Walk_Excludes_Source_Generated_Files_Under_Obj_Generated()
    {
        var generatedDirectory
            = Path
                .Combine(
                    _tempDir,
                    "obj",
                    "Debug",
                    "net9.0",
                    "generated",
                    "App.Generators",
                    "App.Generators");

        Directory
            .CreateDirectory(
                generatedDirectory);

        var generatedFile
            = Path
                .Combine(
                    generatedDirectory,
                    "Greeter.g.cs");

        File
            .WriteAllText(
                generatedFile,
                "namespace Generated; public static class Greeter { }");

        var handWrittenFile
            = Path
                .Combine(
                    _tempDir,
                    "Program.cs");

        File
            .WriteAllText(
                handWrittenFile,
                "namespace App; class Program { }");

        var result
            = FileDiscovery
                .Discover(
                    [
                        _tempDir
                    ])
                .ToList();

        // Only the hand-written file is discovered; both obj/ and the generated/ file
        // are excluded.
        Assert
            .Equal(
                [
                    Path
                        .GetFullPath(
                            handWrittenFile)
                ],
                result);

        Assert
            .DoesNotContain(
                Path
                    .GetFullPath(
                        generatedFile),
                result);
    }

    [Fact]
    public void Directory_Walked_Recursively()
    {
        var sub
            = Path
                .Combine(
                    _tempDir,
                    "sub",
                    "deep");

        Directory
            .CreateDirectory(
                sub);

        var a
            = Path
                .Combine(
                    _tempDir,
                    "A.cs");

        var b
            = Path
                .Combine(
                    sub,
                    "B.cs");

        File
            .WriteAllText(
                a,
                "");

        File
            .WriteAllText(
                b,
                "");

        var result
            = FileDiscovery
                .Discover(
                    [
                        _tempDir
                    ])
                .ToList();

        Assert
            .Equal(
                2,
                result.Count);

        Assert
            .Contains(
                Path
                    .GetFullPath(
                        a),
                result);

        Assert
            .Contains(
                Path
                    .GetFullPath(
                        b),
                result);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }

        GC
            .SuppressFinalize(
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

        Assert
            .Empty(
                result);
    }

    [Fact]
    public void Missing_Path_Throws()
    {
        Assert
            .Throws<FileNotFoundException>(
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
            = Path
                .Combine(
                    _tempDir,
                    "X.txt");

        File
            .WriteAllText(
                path,
                "");

        var result
            = FileDiscovery
                .Discover(
                    [
                        path
                    ])
                .ToList();

        Assert
            .Empty(
                result);
    }

    [Fact]
    public void Single_Cs_File_Returned()
    {
        var path
            = Path
                .Combine(
                    _tempDir,
                    "X.cs");

        File
            .WriteAllText(
                path,
                "");

        var result
            = FileDiscovery
                .Discover(
                    [
                        path
                    ])
                .ToList();

        Assert
            .Single(
                result);

        Assert
            .Equal(
                Path
                    .GetFullPath(
                        path),
                result[0]);
    }
}
