using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class AssetsFileTests
{
    [Fact]
    public void Parse_Gives_No_Restore_Errors_Without_Logs()
    {
        var directory
            = Directory.CreateTempSubdirectory();

        try
        {
            var assetsPath
                = Path
                    .Combine(
                        directory
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            Assert
                .Empty(
                    AssetsFile
                        .Parse(
                            assetsPath)
                        .RestoreErrors);
        }
        finally
        {
            directory
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_The_Restore_Errors_From_The_Logs()
    {
        var directory
            = Directory.CreateTempSubdirectory();

        try
        {
            var assetsPath
                = Path
                    .Combine(
                        directory
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    """
                    {
                      "targets": { "net9.0": {} },
                      "libraries": {},
                      "packageFolders": {},
                      "logs": [
                        { "code": "NU1603", "level": "Warning", "message": "App depends on Pkg (>= 1.0.0) but Pkg 1.0.0 was not found." },
                        { "code": "NU1101", "level": "Error", "message": "Unable to find package No.Such.Package. No packages exist with this id in source(s): local", "libraryId": "No.Such.Package", "targetGraphs": [ "net9.0" ] },
                        { "level": "Error", "message": "a message without a code" }
                      ]
                    }
                    """);

            var assetsFile
                = AssetsFile
                    .Parse(
                        assetsPath);

            Assert
                .Equal(
                    [
                        "NU1101: Unable to find package No.Such.Package. No packages exist with this id in source(s): local",
                        "a message without a code",
                    ],
                    assetsFile
                        .RestoreErrors);
        }
        finally
        {
            directory
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Resolves_A_Library_Against_A_Non_First_Package_Folder()
    {
        var directory
            = Directory.CreateTempSubdirectory();

        try
        {
            var firstFolder
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directory
                                    .FullName,
                                "first"))
                    .FullName;

            var secondFolder
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directory
                                    .FullName,
                                "second"))
                    .FullName;

            // The library's DLL exists ONLY under the second package folder.
            var libraryDir
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                secondFolder,
                                "pkg",
                                "1.0.0",
                                "lib",
                                "net9.0"));

            var dllPath
                = Path
                    .Combine(
                        libraryDir
                            .FullName,
                        "Pkg.dll");

            File
                .WriteAllBytes(
                    dllPath,
                    []);

            var assetsPath
                = Path
                    .Combine(
                        directory
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    $$"""
                {
                  "targets": {
                    "net9.0": {
                      "Pkg/1.0.0": {
                        "type": "package",
                        "compile": { "lib/net9.0/Pkg.dll": {} }
                      }
                    }
                  },
                  "libraries": { "Pkg/1.0.0": { "type": "package", "path": "pkg/1.0.0" } },
                  "packageFolders": { "{{firstFolder
                        .Replace(
                            '\\',
                            '/')}}": {}, "{{secondFolder
                        .Replace(
                            '\\',
                            '/')}}": {} }
                }
                """);

            var assetsFile
                = AssetsFile
                    .Parse(
                        assetsPath);

            Assert
                .Equal(
                    Path
                        .GetFullPath(
                            dllPath),
                    assetsFile
                        .References
                        .Single()
                        .DllPath);
        }
        finally
        {
            directory
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Resolves_Package_Compile_Dlls_To_Absolute_Paths()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var packagesFolder
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "packages");

            var assetsPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    $$"""
                {
                  "targets": {
                    "net9.0": {
                      "Serilog/3.1.1": { "type": "package", "compile": { "lib/net8.0/Serilog.dll": {} } },
                      "MyLib/1.0.0": { "type": "project", "compile": { "bin/placeholder/MyLib.dll": {} } }
                    }
                  },
                  "libraries": {
                    "Serilog/3.1.1": { "type": "package", "path": "serilog/3.1.1" },
                    "MyLib/1.0.0": { "type": "project" }
                  },
                  "packageFolders": { "{{packagesFolder
                        .Replace(
                            "\\",
                            "\\\\")}}": {} }
                }
                """);

            var assetsFile
                = AssetsFile
                    .Parse(
                        assetsPath);

            var net9References
                = assetsFile
                    .References
                    .Where(
                        reference => reference
                            .TargetFramework
                            == new TargetFramework(
                                "net9.0"))
                    .Select(
                        reference => reference
                            .DllPath)
                    .ToList();

            var expectedSerilog
                = Path
                    .GetFullPath(
                        Path
                            .Combine(
                                packagesFolder,
                                "serilog",
                                "3.1.1",
                                "lib",
                                "net8.0",
                                "Serilog.dll"));

            Assert
                .Equal(
                    [
                        expectedSerilog
                    ],
                    net9References);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void ResolvePackageFolder_Joins_The_Package_Folder_With_The_Library_Path()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var packageFolder
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "packages"))
                    .FullName;

            // The library's restore folder exists on disk under the package folder.
            var libraryFolder
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                packageFolder,
                                "netstandard.library",
                                "2.0.3"))
                    .FullName;

            var assetsPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "project.assets.json");

            // The library id casing in the assets (NETStandard.Library) differs from the
            // lookup (NETStandard.Library) AND from the on-disk path stem (netstandard.library):
            // resolution must be case-insensitive on the id.
            File
                .WriteAllText(
                    assetsPath,
                    $$"""
                {
                  "libraries": { "NETStandard.Library/2.0.3": { "type": "package", "path": "netstandard.library/2.0.3" } },
                  "packageFolders": { "{{packageFolder
                        .Replace(
                            '\\',
                            '/')}}": {} }
                }
                """);

            var assetsFile
                = AssetsFile
                    .Parse(
                        assetsPath);

            var resolved
                = assetsFile
                    .ResolvePackageFolder(
                        "netstandard.library");

            Assert
                .NotNull(
                    resolved);

            Assert
                .True(
                    Directory
                        .Exists(
                            resolved));

            Assert
                .Equal(
                    Path
                        .GetFullPath(
                            libraryFolder),
                    Path
                        .GetFullPath(
                            resolved));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void ResolvePackageFolder_Returns_Null_When_The_Package_Is_Absent()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var packageFolder
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "packages"))
                    .FullName;

            var assetsPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    $$"""
                {
                  "libraries": { "NETStandard.Library/2.0.3": { "type": "package", "path": "netstandard.library/2.0.3" } },
                  "packageFolders": { "{{packageFolder
                        .Replace(
                            '\\',
                            '/')}}": {} }
                }
                """);

            var assetsFile
                = AssetsFile
                    .Parse(
                        assetsPath);

            Assert
                .Null(
                    assetsFile
                        .ResolvePackageFolder(
                            "No.Such.Package"));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
