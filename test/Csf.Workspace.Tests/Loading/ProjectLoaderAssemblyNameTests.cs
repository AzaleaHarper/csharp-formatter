using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderAssemblyNameTests
{
    // The restore graph names a project after its PackageId, and the assets file carries that
    // name; the compilation must carry the assembly's, or an [InternalsVisibleTo] grant naming
    // the assembly misses it (audit PKG, 2026-12-13). The evaluation's AssemblyName comes
    // first, which is the SDK's default, the file name, when the project sets none.
    [Theory]
    [InlineData(
        "<AssemblyName>Real.Name</AssemblyName>",
        "Real.Name")]
    [InlineData(
        "<PackageId>Pkg.Id</PackageId>",
        "App")]
    [InlineData(
        "",
        "App")]
    public void The_Compilation_Is_Named_After_The_Assembly_Not_The_Package(
        string property,
        string expectedAssemblyName)
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup><TargetFramework>net9.0</TargetFramework>{property}</PropertyGroup>
                    </Project>
                    """);

            var assetsPath
                = Path
                    .Combine(
                        Directory
                            .CreateDirectory(
                                Path
                                    .Combine(
                                        directoryInfo
                                            .FullName,
                                        "obj"))
                            .FullName,
                        "project.assets.json");

            // The assets file names the project as the restore graph does: after the package.
            File
                .WriteAllText(
                    assetsPath,
                    """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {}, "project": { "restore": { "projectName": "Pkg.Id" } } }""");

            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            projectPath)
                        .AddMinutes(
                            1));

            var sourcePath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    sourcePath,
                    "class Program { static void Main() { } }");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            sourcePath
                        ]);

            Assert
                .NotNull(
                    loadResult
                        .Model);

            Assert
                .Equal(
                    expectedAssemblyName,
                    loadResult
                        .Model
                        .Compilations
                        .Single()
                        .Compilation
                        .AssemblyName);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}

public sealed class ProjectFileAssemblyNameTests
{
    // The shallow parse's answer: a literal element, the file name beside a PackageId, and
    // nothing for a property-built name or no element at all.
    [Theory]
    [InlineData(
        "<AssemblyName>Lit.Name</AssemblyName>",
        "Lit.Name")]
    [InlineData(
        "<AssemblyName>$(RootNamespace).Impl</AssemblyName>",
        null)]
    [InlineData(
        "<PackageId>Pkg.Id</PackageId>",
        "App")]
    [InlineData(
        "<PackageId>Pkg.Id</PackageId><AssemblyName>Lit.Name</AssemblyName>",
        "Lit.Name")]
    [InlineData(
        "",
        null)]
    public void Parse_Reads_The_Assembly_Name_The_Project_States(
        string property,
        string? expectedAssemblyName)
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup><TargetFramework>net9.0</TargetFramework>{property}</PropertyGroup>
                    </Project>
                    """);

            Assert
                .Equal(
                    expectedAssemblyName,
                    ProjectFile
                        .Parse(
                            projectPath)
                        .AssemblyName);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
