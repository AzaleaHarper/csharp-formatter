using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// The slice-2 wire-in: <see cref="ProjectLoader"/> PREFERS full MSBuild evaluation
/// (<see cref="MSBuildEvaluator"/>) to build each project's model, and falls back to the
/// shallow <see cref="ProjectFile"/> parse when evaluation fails. These tests RUN
/// <c>dotnet msbuild</c> against minimal fixtures (the SDK is present in this environment)
/// so they exercise the real evaluation primary path, not a mock.
/// </summary>
public sealed class ProjectLoaderEvaluationTests
{
    [Fact]
    public void Load_Evaluates_Per_Tfm_Define_Constants_So_A_Net9_Gated_Symbol_Is_Active_Under_Net9_Only()
    {
        // The #245/#246 capability: a `#if NET9_0`-gated declaration is ACTIVE under net9.0
        // (where DefineConstants carries NET9_0) and INACTIVE under netstandard2.0 (where it
        // does not). The shallow parser sees one DefineConstants set and cannot distinguish
        // the two; full per-TFM evaluation can. Asserted through the loaded compilations: the
        // net9.0 compilation binds the gated type, the netstandard2.0 one does not.
        using ProjectFixture projectFixture
            = new();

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
            = ProjectLoader
                .Load(
                    [
                        gatedPath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        var workspaceModel
            = loadResult
                .Model;

        Assert
            .Equal(
                2,
                workspaceModel
                    .Compilations
                    .Count);

        // The net9.0 compilation: NET9_0 is defined, so the #if region compiles and the
        // type exists.
        Assert
            .NotEqual(
                TypeKind.Error,
                CompilationFor(
                    "net9.0",
                    workspaceModel)
                    .GetTypeByMetadataName(
                        "App.ModernOnly")
                    ?.TypeKind
                    ?? TypeKind.Error);

        // The netstandard2.0 compilation: NET9_0 is NOT defined, so the #if region is
        // inactive and the type is absent — proof the per-TFM DefineConstants differ.
        Assert
            .Null(
                CompilationFor(
                    "netstandard2.0",
                    workspaceModel)
                    .GetTypeByMetadataName(
                        "App.ModernOnly"));
    }

    [Fact]
    public void Load_Falls_Back_To_The_Shallow_Parse_When_Evaluation_Fails_On_A_Bad_Global_Json()
    {
        // §3 degraded fallback: a global.json pinning an absent SDK makes `dotnet msbuild`
        // exit non-zero, so evaluation fails. The loader must NOT crash — it falls back to
        // the shallow ProjectFile parse and still builds a model from it (exactly today's
        // behavior). The fixture writes a non-stale assets file so the (best-effort) restore
        // is skipped and the failure is purely the evaluation's.
        using ProjectFixture projectFixture
            = new();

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
            = ProjectLoader
                .Load(
                    [
                        sourcePath
                    ]);

        // The model is still built (from the shallow parse) — no crash, no null model.
        Assert
            .NotNull(
                loadResult
                    .Model);

        var workspaceModel
            = loadResult
                .Model;

        // The shallow parse resolved net9.0 and compiled the source file.
        Assert
            .Equal(
                [
                    new TargetFramework(
                        "net9.0")
                ],
                workspaceModel
                    .Compilations
                    .Select(
                        projectCompilation => projectCompilation
                            .TargetFramework));

        Assert
            .Contains(
                sourcePath,
                workspaceModel
                    .Universe);
    }

    [Fact]
    public void Load_Resolves_A_Define_Constant_From_An_Imported_Props_The_Shallow_Parser_Cannot_See()
    {
        // The discriminator that ONLY full evaluation gets right: a DefineConstants symbol
        // contributed by an imported Directory.Build.props AND composed through `$()`
        // expansion (`$(DefineConstants);IMPORTED_FLAG`). The shallow ProjectFile parser
        // never imports Directory.Build.props for DefineConstants and drops `$(...)` tokens,
        // so it would leave IMPORTED_FLAG undefined; MSBuild evaluation resolves the import
        // and the expansion. A consumer in active (non-#if) code references a type that only
        // exists when IMPORTED_FLAG is defined — so without evaluation the reference fails to
        // bind, with it the type is present.
        using ProjectFixture projectFixture
            = new();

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
            = ProjectLoader
                .Load(
                    [
                        sourcePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        // IMPORTED_FLAG is defined (the import + expansion resolved), so the #if region
        // compiles and the type exists. The shallow parser leaves it undefined → null type.
        Assert
            .NotEqual(
                TypeKind.Error,
                CompilationFor(
                    "net9.0",
                    loadResult
                        .Model)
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

    // A self-contained temp project directory: outside the repo tree, so no ambient
    // Directory.Build.props is imported, and cleaned up on Dispose. Mirrors
    // MSBuildEvaluatorTests.ProjectFixture.
    private sealed class ProjectFixture
        : System.IDisposable
    {
        private readonly DirectoryInfo directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    "csf-loader-eval-");

        public string ProjectPath
            => Path
                .Combine(
                    directoryInfo
                        .FullName,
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
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        fileName);

            File
                .WriteAllText(
                    path,
                    content);

            return Path
                .GetFullPath(
                    path);
        }

        // Writes a non-stale obj/project.assets.json (newer than the .csproj) so the loader
        // treats the project as already restored and the best-effort restore never fires.
        public void WriteFreshAssets(
            string content)
        {
            var objDirectoryPath
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "obj"))
                    .FullName;

            var assetsPath
                = Path
                    .Combine(
                        objDirectoryPath,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    content);

            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            ProjectPath)
                        .AddMinutes(
                            1));
        }

        public void WriteProject(
            string content)
            => File
                .WriteAllText(
                    ProjectPath,
                    content);
    }
}
