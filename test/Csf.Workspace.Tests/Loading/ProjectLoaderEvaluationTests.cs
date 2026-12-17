using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// <see cref="ProjectLoader"/> prefers full MSBuild evaluation (<see cref="MSBuildEvaluator"/>) for
/// each project's model and falls back to the shallow <see cref="ProjectFile"/> parse when
/// evaluation fails. These tests run <c>dotnet msbuild</c> against minimal fixtures, so they
/// exercise the real evaluation path.
/// </summary>
public sealed class ProjectLoaderEvaluationTests
{
    [Fact]
    public void Load_Evaluates_Per_Tfm_Define_Constants_So_A_Net9_Gated_Symbol_Is_Active_Under_Net9_Only()
    {
        // A `#if NET9_0`-gated declaration is active under net9.0 and inactive under
        // netstandard2.0. The shallow parser sees one DefineConstants set and cannot tell the two
        // apart; per-TFM evaluation can.
        using ProjectFixture projectFixture = new();

        projectFixture
            .WriteProject(
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net9.0;netstandard2.0</TargetFrameworks>
                  </PropertyGroup>
                </Project>
                """);

        // The gated type exists only when NET9_0 is defined — i.e. only under net9.0. A
        // consumer in active (non-#if) code references it, so under netstandard2.0 the type
        // is genuinely absent and the reference fails to bind.
        var gatedPath
            = projectFixture
                .WriteFile(
                    """
                    #if NET9_0
                    namespace App { public class ModernOnly { } }
                    #endif
                    """,
                    "ModernOnly.cs");

        var loadResult
            = ProjectLoader.Load(
                [
                    gatedPath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        var workspaceModel
            = loadResult.Model;

        Assert.Equal(
            2,
            workspaceModel
                .Compilations
                .Count);

        // The net9.0 compilation: NET9_0 is defined, so the #if region compiles and the
        // type exists.
        Assert.NotEqual(
            TypeKind.Error,
            CompilationFor(
                "net9.0",
                workspaceModel)
                .GetTypeByMetadataName(
                    "App.ModernOnly")
                ?.TypeKind
                ?? TypeKind.Error);

        // NET9_0 is not defined here, so the type is absent: the per-TFM DefineConstants differ.
        Assert.Null(
            CompilationFor(
                "netstandard2.0",
                workspaceModel)
                .GetTypeByMetadataName(
                    "App.ModernOnly"));
    }

    [Fact]
    public void Load_Falls_Back_To_The_Shallow_Parse_When_Evaluation_Fails_On_A_Bad_Global_Json()
    {
        // A global.json pinning an absent SDK makes `dotnet msbuild` exit non-zero. The loader must
        // fall back to the shallow ProjectFile parse and still build a model. The assets file is
        // non-stale so the best-effort restore is skipped and the only failure is the evaluation's.
        using ProjectFixture projectFixture = new();

        projectFixture
            .WriteFile(
                """{ "sdk": { "version": "99.0.0" } }""",
                "global.json");

        projectFixture
            .WriteProject(
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

        projectFixture
            .WriteFreshAssets(
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

        var sourcePath
            = projectFixture
                .WriteFile(
                    "class Program { static void Main() { } }",
                    "Program.cs");

        var loadResult
            = ProjectLoader.Load(
                [
                    sourcePath,
                ]);

        // The model is still built (from the shallow parse) — no crash, no null model.
        Assert.NotNull(
            loadResult.Model);

        var workspaceModel
            = loadResult.Model;

        // The shallow parse resolved net9.0 and compiled the source file.
        Assert.Equal(
            [
                new TargetFramework(
                    "net9.0"),
            ],
            workspaceModel
                .Compilations
                .Select(
                    projectCompilation => projectCompilation.TargetFramework));

        Assert.Contains(
            sourcePath,
            workspaceModel.Universe);
    }

    [Fact]
    public void Load_Resolves_A_Define_Constant_From_An_Imported_Props_The_Shallow_Parser_Cannot_See()
    {
        // Only full evaluation gets this right: a DefineConstants symbol contributed by an imported
        // Directory.Build.props through `$()` expansion (`$(DefineConstants);IMPORTED_FLAG`). The
        // shallow parser never imports Directory.Build.props for DefineConstants and drops `$(...)`
        // tokens, so a type that exists only under IMPORTED_FLAG would not bind from active code.
        using ProjectFixture projectFixture = new();

        projectFixture
            .WriteFile(
                """
                <Project>
                  <PropertyGroup>
                    <DefineConstants>$(DefineConstants);IMPORTED_FLAG</DefineConstants>
                  </PropertyGroup>
                </Project>
                """,
                "Directory.Build.props");

        projectFixture
            .WriteProject(
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

        var sourcePath
            = projectFixture
                .WriteFile(
                    """
                    #if IMPORTED_FLAG
                    namespace App { public class Imported { } }
                    #endif
                    """,
                    "Imported.cs");

        var loadResult
            = ProjectLoader.Load(
                [
                    sourcePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        // IMPORTED_FLAG is defined, so the import and the expansion both resolved.
        Assert.NotEqual(
            TypeKind.Error,
            CompilationFor(
                "net9.0",
                loadResult.Model)
                .GetTypeByMetadataName(
                    "App.Imported")
                ?.TypeKind
                ?? TypeKind.Error);
    }

    // The compilation for one TFM of the (single, multi-target) loaded project.
    private static Microsoft.CodeAnalysis.CSharp.CSharpCompilation CompilationFor(
        string targetFrameworkMoniker,
        WorkspaceModel workspaceModel)
        => workspaceModel
            .Compilations
            .Single(
                projectCompilation => projectCompilation
                    .TargetFramework
                    .Moniker
                    == targetFrameworkMoniker)
            .Compilation;

    // A temp project directory outside the repo tree, so no ambient Directory.Build.props is
    // imported; deleted on Dispose.
    private sealed class ProjectFixture
        : System.IDisposable
    {
        private readonly DirectoryInfo directoryInfo
            = Directory.CreateTempSubdirectory(
                "csf-loader-eval-");

        public string ProjectPath
            => Path.Combine(
                directoryInfo.FullName,
                "Fixture.csproj");

        public void Dispose()
            => directoryInfo
                .Delete(
                    recursive: true);

        public string WriteFile(
            string content,
            string fileName)
        {
            var path
                = Path.Combine(
                    directoryInfo.FullName,
                    fileName);

            File.WriteAllText(
                path,
                content);

            return Path.GetFullPath(
                path);
        }

        // Writes a non-stale obj/project.assets.json (newer than the .csproj) so the loader
        // treats the project as already restored and the best-effort restore never fires.
        public void WriteFreshAssets(
            string content)
        {
            var objDirectoryPath
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "obj"))
                    .FullName;

            var assetsPath
                = Path.Combine(
                    objDirectoryPath,
                    "project.assets.json");

            File.WriteAllText(
                assetsPath,
                content);

            File.SetLastWriteTimeUtc(
                assetsPath,
                File.GetLastWriteTimeUtc(
                    ProjectPath)
                    .AddMinutes(
                        1));
        }

        public void WriteProject(
            string content)
            => File.WriteAllText(
                ProjectPath,
                content);
    }
}
