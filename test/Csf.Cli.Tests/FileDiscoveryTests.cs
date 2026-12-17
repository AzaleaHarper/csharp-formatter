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

    // Symbolic links need no privileges on Linux and macOS; elsewhere these tests have
    // nothing to check.
    private static bool CanLink
        => OperatingSystem.IsLinux()
            || OperatingSystem.IsMacOS();

    [Fact]
    public void A_Bin_Folder_Above_The_Walked_Directory_Does_Not_Hide_Its_Files()
    {
        var real
            = WriteSource(
                Path
                    .Combine(
                        "bin",
                        "orchard",
                        "Harvest.cs"));

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "bin",
                                    "orchard")
                        ])
                    .ToList());

        Assert
            .Empty(
                FileDiscovery
                    .Discover(
                        [
                            _tempDir
                        ]));
    }

    [Fact]
    public void A_File_Named_Through_A_Link_And_Through_Its_Real_Path_Is_Kept_Once_By_Its_First_Path()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                Path
                    .Combine(
                        "Orchard",
                        "Harvest.cs"));

        LinkDirectory(
            "orchard-link",
            "Orchard");

        var throughLink
            = Path
                .Combine(
                    _tempDir,
                    "orchard-link",
                    "Harvest.cs");

        Assert
            .Equal(
                [
                    Path
                        .GetFullPath(
                            throughLink)
                ],
                FileDiscovery
                    .Discover(
                        [
                            throughLink,
                            real
                        ])
                    .ToList());
    }

    [Fact]
    public void A_Glob_Matches_Files_Under_Its_Literal_Folders()
    {
        // Audit DOC2 (2026-12-13): the help promised globs and csf answered "Path not found".
        var direct
            = WriteSource(
                Path
                    .Combine(
                        "src",
                        "Orchard.cs"));

        var nested
            = WriteSource(
                Path
                    .Combine(
                        "src",
                        "Trees",
                        "Apple.cs"));

        WriteSource(
            Path
                .Combine(
                    "test",
                    "Harvest.cs"));

        Assert
            .Equal(
                [
                    direct,
                    nested
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "src",
                                    "**",
                                    "*.cs")
                        ])
                    .OrderBy(
                        path => path,
                        StringComparer.Ordinal)
                    .ToList());
    }

    [Fact]
    public void A_Glob_Star_Stays_Within_A_Folder_Name()
    {
        var direct
            = WriteSource(
                Path
                    .Combine(
                        "src",
                        "Orchard.cs"));

        WriteSource(
            Path
                .Combine(
                    "src",
                    "Trees",
                    "Apple.cs"));

        Assert
            .Equal(
                [
                    direct
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "src",
                                    "*.cs")
                        ])
                    .ToList());

        Assert
            .Equal(
                [
                    direct
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "src",
                                    "Orch?rd.cs")
                        ])
                    .ToList());
    }

    [Fact]
    public void A_Glob_That_Matches_No_File_Throws()
    {
        WriteSource(
            Path
                .Combine(
                    "src",
                    "Orchard.cs"));

        var exception
            = Assert
                .Throws<FileNotFoundException>(
                    () => FileDiscovery
                        .Discover(
                            [
                                Path
                                    .Combine(
                                        _tempDir,
                                        "src",
                                        "*.vb")
                            ])
                        .ToList());

        Assert
            .StartsWith(
                "No files match: ",
                exception
                    .Message);
    }

    [Fact]
    public void A_Glob_Walk_Skips_What_A_Directory_Walk_Skips()
    {
        var source
            = WriteSource(
                Path
                    .Combine(
                        "src",
                        "Orchard.cs"));

        WriteSource(
            Path
                .Combine(
                    "src",
                    "obj",
                    "Generated.cs"));

        WriteSource(
            Path
                .Combine(
                    "src",
                    "Notes.txt"));

        Assert
            .Equal(
                [
                    source
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "src",
                                    "**")
                        ])
                    .ToList());
    }

    [Fact]
    public void A_Link_Loop_Ends_The_Walk_With_Each_File_Once()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                Path
                    .Combine(
                        "Orchard",
                        "Harvest.cs"));

        LinkDirectory(
            Path
                .Combine(
                    "Orchard",
                    "again"),
            ".");

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            _tempDir
                        ])
                    .ToList());
    }

    // csf writes a file in place, through a link, and the link stays a link.
    [Fact]
    public void A_Link_To_A_File_Named_On_The_Command_Line_Is_Taken()
    {
        if (!CanLink)
        {
            return;
        }

        WriteSource(
            "Harvest.cs");

        var link
            = Path
                .Combine(
                    _tempDir,
                    "HarvestAgain.cs");

        File
            .CreateSymbolicLink(
                link,
                "Harvest.cs");

        Assert
            .Equal(
                [
                    Path
                        .GetFullPath(
                            link)
                ],
                FileDiscovery
                    .Discover(
                        [
                            link
                        ])
                    .ToList());
    }

    [Fact]
    public void A_Path_Through_A_Link_Whose_Target_Runs_Through_Another_Link_Is_Known_As_Its_Real_File()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                Path
                    .Combine(
                        "Orchard",
                        "Rows",
                        "Harvest.cs"));

        LinkDirectory(
            "grove",
            "Orchard");

        LinkDirectory(
            "rows",
            Path
                .Combine(
                    "grove",
                    "Rows"));

        var throughLinks
            = Path
                .Combine(
                    _tempDir,
                    "rows",
                    "Harvest.cs");

        Assert
            .Equal(
                [
                    Path
                        .GetFullPath(
                            throughLinks)
                ],
                FileDiscovery
                    .Discover(
                        [
                            throughLinks,
                            real
                        ])
                    .ToList());
    }

    // 2026-12-13: an npm workspace linked project folders into node_modules; the walk
    // followed the links and every file of those projects was formatted twice, the copy
    // made from the original text written over the parameter reorder.
    [Fact]
    public void A_Walk_Does_Not_Follow_A_Link_To_A_Directory_In_The_Tree()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                Path
                    .Combine(
                        "Orchard",
                        "Services",
                        "HarvestService.cs"));

        LinkDirectory(
            Path
                .Combine(
                    "links",
                    "orchard"),
            Path
                .Combine(
                    "..",
                    "Orchard"));

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            _tempDir
                        ])
                    .ToList());
    }

    // The two tests above would pass on a walk that follows links and drops the second
    // path; these two see the difference: what a link points at outside the walked tree is
    // never reached.
    [Fact]
    public void A_Walk_Does_Not_Follow_A_Link_To_A_Directory_Outside_The_Tree()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                Path
                    .Combine(
                        "tree",
                        "Harvest.cs"));

        WriteSource(
            Path
                .Combine(
                    "shared",
                    "Pruning.cs"));

        LinkDirectory(
            Path
                .Combine(
                    "tree",
                    "shared"),
            Path
                .Combine(
                    "..",
                    "shared"));

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "tree")
                        ])
                    .ToList());
    }

    private void LinkDirectory(
        string relativeLink,
        string target)
    {
        var link
            = Path
                .Combine(
                    _tempDir,
                    relativeLink);

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        link)!);

        Directory
            .CreateSymbolicLink(
                link,
                target);
    }

    [Fact]
    public void A_Walk_Does_Not_Follow_A_Link_To_A_File()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                "Harvest.cs");

        File
            .CreateSymbolicLink(
                Path
                    .Combine(
                        _tempDir,
                        "HarvestAgain.cs"),
                "Harvest.cs");

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            _tempDir
                        ])
                    .ToList());
    }

    [Fact]
    public void A_Walk_Does_Not_Follow_A_Link_To_A_File_Outside_The_Tree()
    {
        if (!CanLink)
        {
            return;
        }

        var real
            = WriteSource(
                Path
                    .Combine(
                        "tree",
                        "Harvest.cs"));

        WriteSource(
            Path
                .Combine(
                    "shared",
                    "Pruning.cs"));

        File
            .CreateSymbolicLink(
                Path
                    .Combine(
                        _tempDir,
                        "tree",
                        "Pruning.cs"),
                Path
                    .Combine(
                        "..",
                        "shared",
                        "Pruning.cs"));

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            Path
                                .Combine(
                                    _tempDir,
                                    "tree")
                        ])
                    .ToList());
    }

    [Fact]
    public void A_Walk_Matches_The_Extension_In_The_Platforms_Casing()
    {
        var lower
            = WriteSource(
                "Harvest.cs");

        var upper
            = WriteSource(
                "Pruning.CS");

        var result
            = FileDiscovery
                .Discover(
                    [
                        _tempDir
                    ])
                .ToList();

        if (OperatingSystem.IsWindows()
            || OperatingSystem.IsMacOS())
        {
            Assert
                .Equal(
                    2,
                    result
                        .Count);

            Assert
                .Contains(
                    upper,
                    result);
        }
        else
        {
            Assert
                .Equal(
                    [
                        lower
                    ],
                    result);
        }
    }

    [Fact]
    public void A_Walk_Skips_Node_Modules()
    {
        var real
            = WriteSource(
                "Harvest.cs");

        WriteSource(
            Path
                .Combine(
                    "node_modules",
                    "orchard-tools",
                    "Vendored.cs"));

        Assert
            .Equal(
                [
                    real
                ],
                FileDiscovery
                    .Discover(
                        [
                            _tempDir
                        ])
                    .ToList());
    }

    // What the walk took before links were left out, kept: hidden entries, and the extension
    // in the platform's casing.
    [Fact]
    public void A_Walk_Takes_Hidden_Files_And_Folders()
    {
        var inHiddenFolder
            = WriteSource(
                Path
                    .Combine(
                        ".orchard",
                        "Harvest.cs"));

        var hiddenFile
            = WriteSource(
                ".Pruning.cs");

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
                result
                    .Count);

        Assert
            .Contains(
                inHiddenFolder,
                result);

        Assert
            .Contains(
                hiddenFile,
                result);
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
                result
                    .Count);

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
        if (Directory
            .Exists(
                _tempDir))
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
    public void Files_Whose_Names_Differ_Only_In_Case_Are_Two_Files_Where_The_File_System_Says_So()
    {
        var lower
            = WriteSource(
                "harvest.cs");

        if (File
            .Exists(
                Path
                    .Combine(
                        _tempDir,
                        "HARVEST.cs")))
        {
            // A file system that ignores case: these are one file.
            return;
        }

        var upper
            = WriteSource(
                "Harvest.cs");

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
                result
                    .Count);

        Assert
            .Contains(
                lower,
                result);

        Assert
            .Contains(
                upper,
                result);
    }

    [Fact]
    public void Missing_Path_Throws()
    {
        Assert
            .Throws<FileNotFoundException>(
                () => FileDiscovery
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
    public void Overlapping_Paths_Yield_Each_File_Once()
    {
        var outer
            = WriteSource(
                "Harvest.cs");

        var inner
            = WriteSource(
                Path
                    .Combine(
                        "Orchard",
                        "Pruning.cs"));

        var result
            = FileDiscovery
                .Discover(
                    [
                        _tempDir,
                        Path
                            .Combine(
                                _tempDir,
                                "Orchard"),
                        inner
                    ])
                .ToList();

        Assert
            .Equal(
                2,
                result
                    .Count);

        Assert
            .Contains(
                outer,
                result);

        Assert
            .Contains(
                inner,
                result);
    }

    private string WriteSource(
        string relativePath)
    {
        var path
            = Path
                .Combine(
                    _tempDir,
                    relativePath);

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        path)!);

        File
            .WriteAllText(
                path,
                "class C { }");

        return Path
            .GetFullPath(
                path);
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
