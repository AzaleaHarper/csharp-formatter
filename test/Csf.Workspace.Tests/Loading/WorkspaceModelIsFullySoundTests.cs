using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Pins the <see cref="WorkspaceModel.IsFullySound"/> contract — the gate that
/// decides whether the cross-file rule may remove anything. A workspace is fully Sound iff at least one project
/// loaded AND every loaded project's <see cref="ProjectLoadOutcome.Soundness"/>
/// is <see cref="ProjectSoundness.Sound"/> — matches the loader's reorder gate.
/// </summary>
/// <remarks>
/// Closes #183. The vacuous "no outcomes ⇒ true" case is explicitly disallowed:
/// an empty Outcomes list typically means the loader didn't see any projects at
/// all (test fixtures, file-only mode), and publishing a fingerprint over that
/// "workspace" would mislead a CrossFile rule into caching against nothing.
/// </remarks>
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

        Assert
            .False(
                workspaceModel
                    .IsFullySound);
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

        Assert
            .False(
                workspaceModel
                    .IsFullySound);
    }

    [Fact]
    public void IsFullySound_Is_False_When_Outcomes_Empty()
    {
        // An empty Outcomes list — e.g. a workspace model assembled in a test without
        // supplying outcomes — must NOT count as Sound. Publishing a fingerprint over
        // an unknown workspace state would invite stale-hit CrossFile caches.
        WorkspaceModel workspaceModel
            = new(
                Compilations: [],
                FormattingScope: [],
                Universe: []);

        Assert
            .False(
                workspaceModel
                    .IsFullySound);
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

        Assert
            .True(
                workspaceModel
                    .IsFullySound);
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
