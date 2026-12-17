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
    // A self-contained temp project directory: outside the repo tree, so no ambient
    // Directory.Build.props is imported, and cleaned up on Dispose.
    [Fact]
    public void EvaluateAll_GivesEvaluateResult_ForSingleAndMultiFrameworkProjects()
    {
        using ProjectFixture projectFixture
            = new();

        // Three shapes in one batch: the ordinary single-framework project (with references
        // carrying PrivateAssets and ReferenceOutputAssembly), a two-framework project with a
        // conditional constant and a `;` in a file name, and a one-entry `<TargetFrameworks>`
        // (cross-targeting with one framework). The batch must give what Evaluate gives for each.
        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <LangVersion>12</LangVersion>
                <DefineConstants>$(DefineConstants);ONLY_A;WITH_SEMI</DefineConstants>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="Multi/Multi.csproj" PrivateAssets="All" />
                <ProjectReference Include="Plural/Plural.csproj" ReferenceOutputAssembly="false" />
              </ItemGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var multiPath
            = projectFixture
                .WriteFile(
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net9.0;netstandard2.0</TargetFrameworks>
                    <Nullable>enable</Nullable>
                    <DefineConstants Condition="'$(TargetFramework)' == 'netstandard2.0'">$(DefineConstants);STD</DefineConstants>
                  </PropertyGroup>
                </Project>
                """,
                    "Multi/Multi.csproj");

        projectFixture
            .WriteFile(
                "namespace Multi; public class A {}",
                "Multi/A.cs");

        var oddName
            = projectFixture
                .WriteFile(
                    "namespace Multi; public class B {}",
                    "Multi/Odd name;here.cs");

        var pluralPath
            = projectFixture
                .WriteFile(
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFrameworks>net9.0</TargetFrameworks>
                    <RootNamespace>Cee.Root</RootNamespace>
                  </PropertyGroup>
                </Project>
                """,
                    "Plural/Plural.csproj");

        projectFixture
            .WriteFile(
                "namespace Cee; public class C {}",
                "Plural/C.cs");

        string[] projectPaths =
        [
            projectFixture
                .ProjectPath,
            multiPath,
            pluralPath
        ];

        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    projectPaths);

        Assert
            .Equal(
                1,
                batchEvaluation
                    .ProcessesStarted);

        Assert
            .Equal(
                3,
                batchEvaluation
                    .Evaluations
                    .Count);

        foreach (var projectPath in projectPaths)
        {
            var single
                = MSBuildEvaluator
                    .Evaluate(
                        projectPath);

            Assert
                .True(
                    single
                        .IsSuccess,
                    single
                        .FailureReason);

            AssertSameEvaluation(
                single
                    .Evaluation!,
                batchEvaluation
                    .Evaluations[projectPath]);
        }

        var multi
            = batchEvaluation
                .Evaluations[multiPath];

        Assert
            .Equal(
                [
                    "net9.0",
                    "netstandard2.0"
                ],
                multi
                    .TargetFrameworks);

        Assert
            .Contains(
                oddName,
                multi
                    .TfmEvaluations["netstandard2.0"]
                    .Compile);

        Assert
            .Contains(
                "STD",
                DefineConstantList(
                    multi,
                    "netstandard2.0"));

        Assert
            .DoesNotContain(
                "STD",
                DefineConstantList(
                    multi,
                    "net9.0"));
    }

    [Fact]
    public void EvaluateAll_LeavesOutAProjectThatCannotBeEvaluated_AndKeepsTheOthers()
    {
        using ProjectFixture projectFixture
            = new();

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

        // A missing import is an evaluation error: MSBuild cannot build this project at all.
        var brokenPath
            = projectFixture
                .WriteFile(
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <Import Project="does-not-exist.props" />
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """,
                    "Broken/Broken.csproj");

        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    [
                        projectFixture
                            .ProjectPath,
                        brokenPath
                    ]);

        Assert
            .True(
                batchEvaluation
                    .Evaluations
                    .ContainsKey(
                        projectFixture
                            .ProjectPath));

        Assert
            .False(
                batchEvaluation
                    .Evaluations
                    .ContainsKey(
                        brokenPath));

        // Left to Evaluate, which reports the failure as before.
        Assert
            .False(
                MSBuildEvaluator
                    .Evaluate(
                        brokenPath)
                    .IsSuccess);
    }

    [Fact]
    public void EvaluateAll_LeavesOutAProjectThatTurnsOffUserImports_WhichEvaluateStillServes()
    {
        using ProjectFixture projectFixture
            = new();

        // The batch reaches a project through the user-extensions ImportAfter of
        // Microsoft.Common.targets; a project that turns that import off never runs csf's target.
        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <ImportUserLocationsByWildcardAfterMicrosoftCommonTargets>false</ImportUserLocationsByWildcardAfterMicrosoftCommonTargets>
              </PropertyGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    [
                        projectFixture
                            .ProjectPath
                    ]);

        Assert
            .Empty(
                batchEvaluation
                    .Evaluations);

        Assert
            .True(
                MSBuildEvaluator
                    .Evaluate(
                        projectFixture
                            .ProjectPath)
                    .IsSuccess);
    }

    [Fact]
    public void EvaluateAll_LeavesOutAProjectWhoseDeclaredFrameworksTheEvaluationContradicts()
    {
        using ProjectFixture projectFixture
            = new();

        // The shallow parse reads the first `<TargetFrameworks>` (two frameworks); MSBuild's last
        // assignment wins (one). The batch evaluated both and the evaluation names one: not the
        // picture Evaluate gives, so the project is left to Evaluate.
        projectFixture
            .WriteProject(
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net9.0;netstandard2.0</TargetFrameworks>
              </PropertyGroup>
              <PropertyGroup>
                <TargetFrameworks>net9.0</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);

        projectFixture
            .WriteFile(
                "namespace App; public static class Program {}",
                "Program.cs");

        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    [
                        projectFixture
                            .ProjectPath
                    ]);

        Assert
            .Empty(
                batchEvaluation
                    .Evaluations);

        var single
            = MSBuildEvaluator
                .Evaluate(
                    projectFixture
                        .ProjectPath);

        Assert
            .Equal(
                [
                    "net9.0"
                ],
                single
                    .Evaluation!
                    .TargetFrameworks);
    }

    [Fact]
    public void EvaluateAll_StartsOneProcessPerGlobalJsonGroup()
    {
        using ProjectFixture projectFixture
            = new();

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

        // A second project under its own global.json (one every installed SDK satisfies): the
        // SDK is resolved from the working directory, so this project needs a process of its own.
        projectFixture
            .WriteFile(
                """{ "sdk": { "version": "1.0.0", "rollForward": "latestMajor" } }""",
                "Pinned/global.json");

        var pinnedPath
            = projectFixture
                .WriteFile(
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                    <RootNamespace>Pinned.Root</RootNamespace>
                  </PropertyGroup>
                </Project>
                """,
                    "Pinned/Pinned.csproj");

        projectFixture
            .WriteFile(
                "namespace Pinned; public class P {}",
                "Pinned/P.cs");

        var batchEvaluation
            = MSBuildEvaluator
                .EvaluateAll(
                    [
                        projectFixture
                            .ProjectPath,
                        pinnedPath
                    ]);

        Assert
            .Equal(
                2,
                batchEvaluation
                    .ProcessesStarted);

        Assert
            .Equal(
                2,
                batchEvaluation
                    .Evaluations
                    .Count);

        Assert
            .Equal(
                "Pinned.Root",
                batchEvaluation
                    .Evaluations[pinnedPath]
                    .TfmEvaluations["net9.0"]
                    .RootNamespace);

        AssertSameEvaluation(
            MSBuildEvaluator
                .Evaluate(
                    pinnedPath)
                .Evaluation!,
            batchEvaluation
                .Evaluations[pinnedPath]);
    }

    // Field by field: the records hold lists, whose equality is by reference.
    private static void AssertSameEvaluation(
        ProjectEvaluation expected,
        ProjectEvaluation actual)
    {
        Assert
            .Equal(
                expected
                    .ProjectFilePath,
                actual
                    .ProjectFilePath);

        Assert
            .Equal(
                expected
                    .TargetFrameworks,
                actual
                    .TargetFrameworks);

        Assert
            .Equal(
                expected
                    .TfmEvaluations
                    .Keys
                    .Order(),
                actual
                    .TfmEvaluations
                    .Keys
                    .Order());

        foreach (var (targetFramework, expectedTfm) in expected
            .TfmEvaluations)
        {
            var actualTfm
                = actual
                    .TfmEvaluations[targetFramework];

            Assert
                .Equal(
                    expectedTfm
                        .AssemblyName,
                    actualTfm
                        .AssemblyName);

            Assert
                .Equal(
                    expectedTfm
                        .Compile
                        .Order(),
                    actualTfm
                        .Compile
                        .Order());

            Assert
                .Equal(
                    expectedTfm
                        .DefineConstants,
                    actualTfm
                        .DefineConstants);

            Assert
                .Equal(
                    expectedTfm
                        .ImplicitUsings,
                    actualTfm
                        .ImplicitUsings);

            Assert
                .Equal(
                    expectedTfm
                        .LangVersion,
                    actualTfm
                        .LangVersion);

            Assert
                .Equal(
                    expectedTfm
                        .Nullable,
                    actualTfm
                        .Nullable);

            Assert
                .Equal(
                    expectedTfm
                        .OutputType,
                    actualTfm
                        .OutputType);

            Assert
                .Equal(
                    expectedTfm
                        .ProjectReferences,
                    actualTfm
                        .ProjectReferences);

            Assert
                .Equal(
                    expectedTfm
                        .RootNamespace,
                    actualTfm
                        .RootNamespace);
        }
    }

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
                    projectFixture
                        .ProjectPath);

        Assert
            .False(
                evaluationResult
                    .IsSuccess);

        Assert
            .Null(
                evaluationResult
                    .Evaluation);

        Assert
            .NotNull(
                evaluationResult
                    .FailureReason);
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
                    projectFixture
                        .ProjectPath);

        Assert
            .True(
                evaluationResult
                    .IsSuccess,
                evaluationResult
                    .FailureReason);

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
                    projectFixture
                        .ProjectPath);

        Assert
            .True(
                evaluationResult
                    .IsSuccess,
                evaluationResult
                    .FailureReason);

        Assert
            .Equal(
                3,
                evaluationResult
                    .ProcessesStarted);

        var tfmEvaluations
            = evaluationResult
                .Evaluation!
                .TfmEvaluations;

        Assert
            .Contains(
                "FIXTURE_STANDARD",
                tfmEvaluations["netstandard2.0"]
                    .DefineConstants);

        Assert
            .DoesNotContain(
                "FIXTURE_STANDARD",
                tfmEvaluations["net9.0"]
                    .DefineConstants);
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
                    projectFixture
                        .ProjectPath);

        Assert
            .True(
                evaluationResult
                    .IsSuccess,
                evaluationResult
                    .FailureReason);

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
                projectEvaluation
                    .TargetFrameworks,
                targetFramework => targetFramework
                    .Contains(
                        '$'));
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
                    projectFixture
                        .ProjectPath);

        Assert
            .True(
                evaluationResult
                    .IsSuccess,
                evaluationResult
                    .FailureReason);

        var projectEvaluation
            = evaluationResult
                .Evaluation!;

        Assert
            .Equal(
                [
                    "net9.0"
                ],
                projectEvaluation
                    .TargetFrameworks);

        var tfmEvaluation
            = projectEvaluation
                .TfmEvaluations["net9.0"];

        Assert
            .Equal(
                "FixtureAssembly",
                tfmEvaluation
                    .AssemblyName);

        Assert
            .True(
                tfmEvaluation
                    .ImplicitUsings);

        Assert
            .Equal(
                "enable",
                tfmEvaluation
                    .Nullable);

        Assert
            .NotEqual(
                string.Empty,
                tfmEvaluation
                    .DefineConstants);

        // The Compile set holds absolute paths; the fixture source must be one of them.
        Assert
            .Contains(
                sourcePath,
                tfmEvaluation
                    .Compile);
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
                    projectFixture
                        .ProjectPath);

        Assert
            .True(
                evaluationResult
                    .IsSuccess,
                evaluationResult
                    .FailureReason);

        Assert
            .Equal(
                1,
                evaluationResult
                    .ProcessesStarted);

        var tfmEvaluation
            = evaluationResult
                .Evaluation!
                .TfmEvaluations["net9.0"];

        Assert
            .Equal(
                "12",
                tfmEvaluation
                    .LangVersion);

        Assert
            .Contains(
                sourcePath,
                tfmEvaluation
                    .Compile);

        Assert
            .Contains(
                "FIXTURE_SINGLE",
                tfmEvaluation
                    .DefineConstants);
    }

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

            Directory
                .CreateDirectory(
                    Path
                        .GetDirectoryName(
                            path)!);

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
