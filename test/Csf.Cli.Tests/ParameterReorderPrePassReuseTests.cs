using Csf.Workspace;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Through a loader that hands back the same model with a session's cache, a second pre-pass
/// over ANOTHER scope of the workspace takes the kept workspace-wide analysis (the published
/// model is the very instance) and does only its own scope's work: the rewrites fall on the
/// in-scope and out-of-scope sides as this run's scope says.
/// </summary>
public sealed class ParameterReorderPrePassReuseTests
{
    [Fact]
    public async Task A_Second_Run_Over_Another_Scope_Reuses_The_Analysis_And_Splits_For_Its_Own_Scope()
    {
        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-prepass-reuse-");

        try
        {
            var callerPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "A.cs");

            var siblingPath
                = Path
                    .Combine(
                        directoryInfo
                            .FullName,
                        "B.cs");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo
                                .FullName,
                            "Tiny.csproj"),
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    callerPath,
                    """namespace Tiny { class A { void M() { B.Accept("x", 1); } } }""");

            File
                .WriteAllText(
                    siblingPath,
                    """namespace Tiny { public class B { public static void Accept(string value, int n) { } } }""");

            CachingLoader cachingLoader
                = new();

            var first
                = await ParameterReorderPrePass
                    .RunAsync(
                        [
                            callerPath
                        ],
                        memberReorderEnabled: true,
                        parameterReorderEnabled: true,
                        cachingLoader);

            var second
                = await ParameterReorderPrePass
                    .RunAsync(
                        [
                            siblingPath
                        ],
                        memberReorderEnabled: true,
                        parameterReorderEnabled: true,
                        cachingLoader);

            Assert
                .Equal(
                    2,
                    cachingLoader
                        .Loads);

            Assert
                .NotNull(
                    cachingLoader
                        .Analyses
                        .ReorderAnalysisOf(
                            cachingLoader
                                .Loaded!
                                .LoadResult
                                .Model!,
                            parameterReorderEnabled: true));

            // The published model is the kept analysis's: one instance for both runs.
            Assert
                .Same(
                    first
                        .WorkspaceModel,
                    second
                        .WorkspaceModel);

            // Both files are rewritten (the declaration and its call); each run puts them on
            // the side its own scope says.
            Assert
                .Equal(
                    [
                        callerPath
                    ],
                    first
                        .InScope
                        .Keys);

            Assert
                .Equal(
                    [
                        siblingPath
                    ],
                    first
                        .OutOfScope
                        .Keys);

            Assert
                .Equal(
                    [
                        siblingPath
                    ],
                    second
                        .InScope
                        .Keys);

            Assert
                .Equal(
                    [
                        callerPath
                    ],
                    second
                        .OutOfScope
                        .Keys);

            Assert
                .Equal(
                    first
                        .OutOfScope[siblingPath],
                    second
                        .InScope[siblingPath]);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A warm session in miniature: the first load is the loader's, every later one is the same
    // model with the same cache.
    private sealed class CachingLoader
        : IWorkspaceLoader
    {
        public WorkspaceAnalysisCache Analyses { get; }
            = new();

        public LoadedWorkspace? Loaded { get; private set; }

        public int Loads { get; private set; }

        public LoadedWorkspace Load(
            IReadOnlyList<string> formattingScope)
        {
            Loads++;

            return Loaded
                ??= new LoadedWorkspace(
                    Analyses,
                    ProjectLoader
                        .Load(
                            formattingScope));
        }
    }
}
