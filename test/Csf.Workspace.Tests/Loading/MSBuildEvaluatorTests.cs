using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Integration tests for <see cref="MSBuildEvaluator"/>: each RUNS <c>dotnet msbuild</c>
/// against a minimal fixture <c>.csproj</c> written to a temp directory (outside the repo,
/// so no ambient <c>Directory.Build.props</c> is inherited). The SDK is available in this
/// environment; these prove the invoker's real round-trip, not a mock.
/// </summary>
public sealed class MSBuildEvaluatorTests
{
    [Fact]
    public void Evaluate_BadSdkPin_ReturnsFailure_WithoutThrowing()
    {
        using ProjectFixture projectFixture
            = new();

        // A global.json pinning a non-existent SDK makes `dotnet msbuild` exit non-zero and
        // print the installed-SDK list (not JSON) — both the exit guard and the parse guard
        // must fire, and Evaluate must return a failure rather than throw (§3 fallback).
        projectFixture
            .WriteFile(
                """{ "sdk": { "version": "99.0.0" } }""",
                "global.json");

        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture.ProjectPath);

        Assert
            .False(
                evaluationResult.IsSuccess);

        Assert
            .Null(
                evaluationResult.Evaluation);

        Assert
            .NotNull(
                evaluationResult.FailureReason);
    }

    [Fact]
    public void Evaluate_MultiTargetFramework_DefineConstantsDifferPerTfm()
    {
        using ProjectFixture projectFixture
            = new();

        // A net9.0-only DefineConstant guarded by a TFM condition: the #245/#246 capability
        // the shallow parser cannot reproduce. Both TFMs must come back, and MODERN_ONLY
        // must be present under net9.0 yet ABSENT under netstandard2.0.
        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net9.0;netstandard2.0</TargetFrameworks>
              </PropertyGroup>
              <PropertyGroup Condition="'$(TargetFramework)'=='net9.0'">
                <DefineConstants>$(DefineConstants);MODERN_ONLY</DefineConstants>
              </PropertyGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture.ProjectPath);

        Assert
            .True(
                evaluationResult.IsSuccess,
                evaluationResult.FailureReason);

        var projectEvaluation
            = evaluationResult
                .Evaluation!;

        Assert
            .Equal(
                [
                    "net9.0",
                    "netstandard2.0"
                ],
                projectEvaluation
                    .TargetFrameworks
                    .OrderBy(
                        targetFramework => targetFramework,
                        System
                            .StringComparer
                            .Ordinal));

        Assert
            .Contains(
                "MODERN_ONLY",
                DefineConstantList(
                    projectEvaluation,
                    "net9.0"));

        Assert
            .DoesNotContain(
                "MODERN_ONLY",
                DefineConstantList(
                    projectEvaluation,
                    "netstandard2.0"));
    }

    private static string[] DefineConstantList(
        ProjectEvaluation projectEvaluation,
        string targetFramework)
        => projectEvaluation
            .TfmEvaluations[targetFramework]
            .DefineConstants
            .Split(
                ';',
                System
                    .StringSplitOptions
                    .RemoveEmptyEntries
                    | System
                        .StringSplitOptions
                        .TrimEntries);

    // A multi-TFM project still needs one call per framework after the first: the first call
    // evaluates the outer build, whose items and symbols are not any framework's.
    [Fact]
    public void Evaluate_MultiTargetFramework_StartsOneProcessPerFrameworkAfterTheFirst()
    {
        using ProjectFixture projectFixture
            = new();

        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net9.0;netstandard2.0</TargetFrameworks>
                <DefineConstants Condition="'$(TargetFramework)' == 'netstandard2.0'">$(DefineConstants);FIXTURE_STANDARD</DefineConstants>
              </PropertyGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture.ProjectPath);

        Assert
            .True(
                evaluationResult.IsSuccess,
                evaluationResult.FailureReason);

        Assert
            .Equal(
                3,
                evaluationResult.ProcessesStarted);

        var tfmEvaluations
            = evaluationResult
                .Evaluation!
                .TfmEvaluations;

        Assert
            .Contains(
                "FIXTURE_STANDARD",
                tfmEvaluations["netstandard2.0"].DefineConstants);

        Assert
            .DoesNotContain(
                "FIXTURE_STANDARD",
                tfmEvaluations["net9.0"].DefineConstants);
    }

    [Fact]
    public void Evaluate_PhantomConditionTargetFrameworks_ResolvesWithoutDollarToken()
    {
        using ProjectFixture projectFixture
            = new();

        // The #237 shape: a real list guarded by one condition and a `$(...)`-carrying
        // complement guarded by the other. The shallow parser yields a phantom
        // `$(LibraryFrameworks)` TFM; full evaluation resolves the condition, so no
        // `$(...)` token survives in the resolved list.
        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks Condition="'$(LibraryFrameworks)'==''">net9.0;netstandard2.0</TargetFrameworks>
                <TargetFrameworks Condition="'$(LibraryFrameworks)'!=''">$(LibraryFrameworks)</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture.ProjectPath);

        Assert
            .True(
                evaluationResult.IsSuccess,
                evaluationResult.FailureReason);

        var projectEvaluation
            = evaluationResult
                .Evaluation!;

        Assert
            .Equal(
                [
                    "net9.0",
                    "netstandard2.0"
                ],
                projectEvaluation
                    .TargetFrameworks
                    .OrderBy(
                        targetFramework => targetFramework,
                        System
                            .StringComparer
                            .Ordinal));

        Assert
            .DoesNotContain(
                projectEvaluation.TargetFrameworks,
                targetFramework => targetFramework.Contains('$'));
    }

    [Fact]
    public void Evaluate_SingleTargetFramework_ResolvesPropertiesAndCompileSet()
    {
        using ProjectFixture projectFixture
            = new();

        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <AssemblyName>FixtureAssembly</AssemblyName>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        var sourcePath
            = projectFixture
                .WriteFile(
                    "namespace App; public static class Program {}",
                    "Program.cs");

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture.ProjectPath);

        Assert
            .True(
                evaluationResult.IsSuccess,
                evaluationResult.FailureReason);

        var projectEvaluation
            = evaluationResult
                .Evaluation!;

        Assert
            .Equal(
                [
                    "net9.0"
                ],
                projectEvaluation.TargetFrameworks);

        var tfmEvaluation
            = projectEvaluation
                .TfmEvaluations["net9.0"];

        Assert
            .Equal(
                "FixtureAssembly",
                tfmEvaluation.AssemblyName);

        Assert
            .True(
                tfmEvaluation.ImplicitUsings);

        Assert
            .Equal(
                "enable",
                tfmEvaluation.Nullable);

        Assert
            .NotEqual(
                string.Empty,
                tfmEvaluation.DefineConstants);

        // The Compile set holds absolute paths; the fixture source must be one of them.
        Assert
            .Contains(
                sourcePath,
                tfmEvaluation.Compile);
    }

    // One `dotnet msbuild` process per single-TFM project: the first call carries the
    // per-framework properties and items, so there is no second call. On the reference corpus
    // the evaluation processes were the loader's whole cost (234 CPU-s over 89 compilations).
    [Fact]
    public void Evaluate_SingleTargetFramework_StartsOneProcess()
    {
        using ProjectFixture projectFixture
            = new();

        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <LangVersion>12</LangVersion>
                <DefineConstants>$(DefineConstants);FIXTURE_SINGLE</DefineConstants>
              </PropertyGroup>
            </Project>
            """);

        var sourcePath
            = projectFixture
                .WriteFile(
                    "namespace App; public static class Program {}",
                    "Program.cs");

        var evaluationResult
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture.ProjectPath);

        Assert
            .True(
                evaluationResult.IsSuccess,
                evaluationResult.FailureReason);

        Assert
            .Equal(
                1,
                evaluationResult.ProcessesStarted);

        var tfmEvaluation
            = evaluationResult
                .Evaluation!
                .TfmEvaluations["net9.0"];

        Assert
            .Equal(
                "12",
                tfmEvaluation.LangVersion);

        Assert
            .Contains(
                sourcePath,
                tfmEvaluation.Compile);

        Assert
            .Contains(
                "FIXTURE_SINGLE",
                tfmEvaluation.DefineConstants);
    }

    // A self-contained temp project directory: outside the repo tree, so no ambient
    // Directory.Build.props is imported, and cleaned up on Dispose.
    private sealed class ProjectFixture
        : System.IDisposable
    {
        private readonly DirectoryInfo directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    "csf-msbuild-eval-");

        public string ProjectPath
            => Path
                .Combine(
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
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        fileName);

            File
                .WriteAllText(
                    path,
                    content);

            return Path
                .GetFullPath(
                    path);
        }

        public void WriteProject(
            string content)
            => File
                .WriteAllText(
                    ProjectPath,
                    content);
    }
}
