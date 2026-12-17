using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// <see cref="WorkspaceModel.IsFullySound"/> decides whether the cross-file rule may remove
/// anything: at least one project loaded and every loaded project
/// <see cref="ProjectSoundness.Sound"/>, matching the loader's reorder gate.
/// </summary>
public sealed class WorkspaceModelIsFullySoundTests
{
    [Fact]
    public void IsFullySound_Is_False_When_Any_Outcome_Is_Degraded()
    {
        WorkspaceModel workspaceModel
            = new(
                Compilations: [],
                FormattingScope: [],
                LoadOutcomes: [
                    OutcomeOf(
                        "A.csproj",
                        ProjectSoundness.Sound),
                    OutcomeOf(
                        "B.csproj",
                        ProjectSoundness.Degraded),
                ],
                Universe: []);

        Assert.False(
            workspaceModel.IsFullySound);
    }

    [Fact]
    public void IsFullySound_Is_False_When_Any_Outcome_Is_Failed()
    {
        WorkspaceModel workspaceModel
            = new(
                Compilations: [],
                FormattingScope: [],
                LoadOutcomes: [
                    OutcomeOf(
                        "A.csproj",
                        ProjectSoundness.Sound),
                    OutcomeOf(
                        "B.csproj",
                        ProjectSoundness.Failed),
                ],
                Universe: []);

        Assert.False(
            workspaceModel.IsFullySound);
    }

    [Fact]
    public void IsFullySound_Is_False_When_Outcomes_Empty()
    {
        // An empty Outcomes list means no project was seen (a model assembled in a test, file-only
        // mode), so it must not count as Sound: a removal authorised over it would rest on nothing.
        WorkspaceModel workspaceModel
            = new(
                Compilations: [],
                FormattingScope: [],
                Universe: []);

        Assert.False(
            workspaceModel.IsFullySound);
    }

    [Fact]
    public void IsFullySound_Is_True_When_Every_Outcome_Is_Sound()
    {
        WorkspaceModel workspaceModel
            = new(
                Compilations: [],
                FormattingScope: [],
                LoadOutcomes: [
                    OutcomeOf(
                        "A.csproj",
                        ProjectSoundness.Sound),
                    OutcomeOf(
                        "B.csproj",
                        ProjectSoundness.Sound),
                ],
                Universe: []);

        Assert.True(
            workspaceModel.IsFullySound);
    }

    private static ProjectLoadOutcome OutcomeOf(
        string projectFilePath,
        ProjectSoundness soundness)
        => new(
            Detail: null,
            Project: new ProjectFile(
                CompileFiles: [],
                ConditionalDefineConstants: [],
                DefineConstants: [],
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Disable,
                ProjectFilePath: projectFilePath,
                ProjectReferences: [],
                TargetFrameworks: []),
            Soundness: soundness);
}
