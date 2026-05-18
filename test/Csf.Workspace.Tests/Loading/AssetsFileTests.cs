using System.IO;
using System.Linq;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class AssetsFileTests
{
    [Fact]
    public void Parse_Resolves_Package_Compile_Dlls_To_Absolute_Paths()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            var packagesFolder = Path.Combine(
                directoryInfo
                    .FullName,
                "packages");

            var assetsPath = Path.Combine(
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

            var assetsFile = AssetsFile.Parse(
                assetsPath);

            var net9References
                = assetsFile
                    .References
                    .Where(reference => reference.TargetFramework == new TargetFramework("net9.0"))
                    .Select(
                        reference =>
                        reference
                            .DllPath)
                    .ToList();

            var expectedSerilog = Path.GetFullPath(
                Path.Combine(
                    packagesFolder,
                    "serilog",
                    "3.1.1",
                    "lib",
                    "net8.0",
                    "Serilog.dll"));

            Assert.Equal(
                [
                    expectedSerilog],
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
