using System.IO;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectFileTests
{
    [Fact]
    public void CompileFiles_Honours_Compile_Remove()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Kept.cs"),
                "class Kept { }");

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Dropped.cs"),
                "class Dropped { }");

            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "App.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><Compile Remove="Dropped.cs" /></ItemGroup>
                </Project>
                """);

            var compileFiles
                = ProjectFile
                    .Parse(
                        projectPath)
                    .CompileFiles;

            Assert.Contains(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Kept.cs"),
                compileFiles);

            Assert.DoesNotContain(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Dropped.cs"),
                compileFiles);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void CompileFiles_Is_Empty_When_Default_Compile_Items_Are_Disabled()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Ignored.cs"),
                "class Ignored { }");

            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "App.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                  </PropertyGroup>
                </Project>
                """);

            Assert.Empty(
                ProjectFile
                    .Parse(
                        projectPath)
                    .CompileFiles);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void DefineConstantsFor_Excludes_Constants_From_A_Non_Matching_Tfm_Condition()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "App.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net8.0;net9.0</TargetFrameworks>
                    <DefineConstants>ALWAYS</DefineConstants>
                  </PropertyGroup>
                  <PropertyGroup Condition="'$(TargetFramework)' == 'net8.0'">
                    <DefineConstants>$(DefineConstants);LEGACY</DefineConstants>
                  </PropertyGroup>
                </Project>
                """);

            var projectFile = ProjectFile.Parse(
                projectPath);

            Assert.Equal(
                [
                    "ALWAYS",
                    "LEGACY"],
                projectFile
                    .DefineConstantsFor(
                        new TargetFramework(
                        "net8.0")));

            Assert.Equal(
                [
                    "ALWAYS"],
                projectFile
                    .DefineConstantsFor(
                        new TargetFramework(
                        "net9.0")));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_Multiple_TargetFrameworks_And_ProjectReferences()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "Lib.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net8.0;net9.0</TargetFrameworks>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Other\Other.csproj" />
                  </ItemGroup>
                </Project>
                """);

            var projectFile = ProjectFile.Parse(
                projectPath);

            Assert.Equal(
                [
                    new TargetFramework(
                        "net8.0"),
                    new TargetFramework(
                        "net9.0")],
                projectFile
                    .TargetFrameworks);

            var expectedReference = Path.GetFullPath(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "..",
                    "Other",
                    "Other.csproj"));

            Assert.Equal(
                [
                    expectedReference],
                projectFile
                    .ProjectReferencePaths);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Parse_Reads_Single_TargetFramework_And_DefaultCompileItems()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "App.csproj");

            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <DefineConstants>DEBUG;CUSTOM</DefineConstants>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Program.cs"),
                "class Program { }");

            Directory.CreateDirectory(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "obj"));

            File.WriteAllText(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "obj",
                    "Generated.cs"),
                "class Generated { }");

            var projectFile = ProjectFile.Parse(
                projectPath);

            Assert.Equal(
                [
                    new TargetFramework(
                        "net9.0")],
                projectFile
                    .TargetFrameworks);

            Assert.Equal(
                [
                    "DEBUG",
                    "CUSTOM"],
                projectFile
                    .DefineConstants);

            Assert.Contains(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "Program.cs"),
                projectFile
                    .CompileFiles);

            Assert.DoesNotContain(
                projectFile
                    .CompileFiles,
                file =>
                    file
                        .Contains(
                            $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
