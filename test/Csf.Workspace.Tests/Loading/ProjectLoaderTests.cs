using System.IO;
using System.Linq;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderTests
{
    [Fact]
    public void ExternalProjectReferenceAssembly_Finds_The_Build_Output_Dll_For_A_Tfm()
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
                "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            // A typical SDK build output layout: bin/<Config>/<TFM>/<AssemblyName>.dll.
            var outputDir = Directory.CreateDirectory(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "bin",
                    "Debug",
                    "net9.0"));

            var dllPath = Path.Combine(
                outputDir
                    .FullName,
                "Lib.dll");

            File.WriteAllBytes(
                dllPath,
                []);

            var resolved = ProjectLoader.ExternalProjectReferenceAssembly(
                projectPath,
                new TargetFramework(
                    "net9.0"));

            Assert.Equal(
                Path.GetFullPath(
                    dllPath),
                resolved);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void ExternalProjectReferenceAssembly_Is_Null_When_No_Build_Output_Exists()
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
                "<Project Sdk=\"Microsoft.NET.Sdk\" />");

            Assert.Null(
                ProjectLoader.ExternalProjectReferenceAssembly(
                    projectPath,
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
    public void Load_Builds_One_Compilation_Per_Tfm_When_Assets_Are_Present()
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
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            var sourcePath = Path.Combine(
                directoryInfo
                    .FullName,
                "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { static void Main() { } }");

            var objDirectory = Directory.CreateDirectory(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "obj"));

            var assetsPath = Path.Combine(
                objDirectory
                    .FullName,
                "project.assets.json");

            File.WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            // Make the assets file newer than the project so it is not stale.
            File.SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));

            var loadResult = ProjectLoader.Load(
                [
                    sourcePath]);

            Assert.True(
                loadResult
                    .ReorderEnabled,
                loadResult
                    .DisabledReason);

            var workspaceModel = loadResult
                .Model!;

            Assert.Equal(
                [
                    new TargetFramework(
                        "net9.0")],
                workspaceModel
                    .Compilations
                    .Select(
                        compilation =>
                        compilation
                            .TargetFramework));

            Assert.Equal(
                [
                    sourcePath],
                workspaceModel
                    .FormattingScope);

            Assert.Contains(
                sourcePath,
                workspaceModel
                    .Universe);

            Assert.Single(
                workspaceModel
                    .Compilations[0]
                    .Compilation
                    .SyntaxTrees);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Disables_Reorder_When_A_ProjectReference_Points_Outside_The_Loaded_Set()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "App.csproj");

            // ProjectReference points to a .csproj that does not exist on disk.
            // SolutionLocator's phantom-path guard (File.Exists check) prevents it from
            // being added to the loaded set, so Fix 1's out-of-set check fires.
            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="Missing\Missing.csproj" /></ItemGroup>
                </Project>
                """);

            var sourcePath = Path.Combine(
                directoryInfo
                    .FullName,
                "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { static void Main() { } }");

            var objDirectory = Directory.CreateDirectory(
                Path.Combine(
                    directoryInfo
                        .FullName,
                    "obj"));

            var assetsPath = Path.Combine(
                objDirectory
                    .FullName,
                "project.assets.json");

            File.WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            // Make the assets file newer than the project so restore is not attempted.
            File.SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));

            var loadResult = ProjectLoader.Load(
                [
                    sourcePath]);

            Assert.False(
                loadResult
                    .ReorderEnabled);

            Assert.NotNull(
                loadResult
                    .DisabledReason);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public void Load_Disables_Reorder_When_A_Project_Has_No_Restore_Output()
    {
        var directoryInfo = Directory.CreateTempSubdirectory();

        try
        {
            var projectPath = Path.Combine(
                directoryInfo
                    .FullName,
                "App.csproj");

            // A reference to a package that does not exist makes `dotnet restore`
            // genuinely fail, so no project.assets.json is produced — the loader
            // must disable reorder rather than build a BCL-only compilation.
            File.WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><PackageReference Include="This.Package.Does.Not.Exist.Csf" Version="0.0.0" /></ItemGroup>
                </Project>
                """);

            var sourcePath = Path.Combine(
                directoryInfo
                    .FullName,
                "Program.cs");

            File.WriteAllText(
                sourcePath,
                "class Program { }");

            var loadResult = ProjectLoader.Load(
                [
                    sourcePath]);

            Assert.False(
                loadResult
                    .ReorderEnabled);

            Assert.NotNull(
                loadResult
                    .DisabledReason);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
