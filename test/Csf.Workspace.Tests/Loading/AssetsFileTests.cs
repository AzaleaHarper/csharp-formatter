using System.IO;
using System.Linq;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class AssetsFileTests
{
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
                        Path.Combine(
                            directory
                                .FullName,
                            "first"))
                    .FullName;

            var secondFolder
                = Directory
                    .CreateDirectory(
                        Path.Combine(
                            directory
                                .FullName,
                            "second"))
                    .FullName;

            // The library's DLL exists ONLY under the second package folder.
            var libraryDir
                = Directory.CreateDirectory(
                    Path.Combine(
                        secondFolder,
                        "pkg",
                        "1.0.0",
                        "lib",
                        "net9.0"));

            var dllPath
                = Path.Combine(
                    libraryDir
                        .FullName,
                    "Pkg.dll");

            File.WriteAllBytes(
                dllPath,
                []);

            var assetsPath
                = Path.Combine(
                    directory
                        .FullName,
                    "project.assets.json");

            File.WriteAllText(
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
                = AssetsFile.Parse(
                    assetsPath);

            Assert.Equal(
                Path.GetFullPath(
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
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "packages");

            var assetsPath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "project.assets.json");

            File.WriteAllText(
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
                = AssetsFile.Parse(
                    assetsPath);

            var net9References
                = assetsFile
                    .References
                    .Where(reference => reference.TargetFramework == new TargetFramework("net9.0"))
                    .Select(reference => reference.DllPath)
                    .ToList();

            var expectedSerilog
                = Path.GetFullPath(
                    Path.Combine(
                        packagesFolder,
                        "serilog",
                        "3.1.1",
                        "lib",
                        "net8.0",
                        "Serilog.dll"));

            Assert.Equal(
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
}
