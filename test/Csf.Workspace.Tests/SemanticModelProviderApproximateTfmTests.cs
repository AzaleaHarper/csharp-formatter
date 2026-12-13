using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Pins <see cref="SemanticModelProvider.ProjectHasApproximateTfmReferences"/> — the per-file
/// host-fallback FLOOR (spec § 6) the nullable-sensitive removal rules gate on. True when the
/// file's project has ANY TFM compilation built against APPROXIMATE host-fallback references
/// (<see cref="ProjectCompilation.ReferencesAreApproximate"/>); false for an accurate-refs
/// project and for the no-workspace single-file path (those stay byte-identical).
/// </summary>
[Collection("ActiveWorkspace")]
public sealed class SemanticModelProviderApproximateTfmTests
{
    private const string FilePath
        = "/repo/C.cs";

    [Fact]
    public void False_When_No_Workspace_Is_Published()
    {
        // Single-file / no-workspace mode: the floor never fires, so the rule keeps its full fold.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        Assert
            .False(
                SemanticModelProvider
                    .ProjectHasApproximateTfmReferences(
                        BoundTree()));
    }

    private static SyntaxTree BoundTree()
        => CSharpSyntaxTree
            .ParseText(
                "class C { }",
                path: FilePath);

    [Fact]
    public void False_When_The_Files_Only_Tfm_Has_Accurate_References()
    {
        PublishWorkspaceWith(
            referencesAreApproximate: false);

        Assert
            .False(
                SemanticModelProvider
                    .ProjectHasApproximateTfmReferences(
                        BoundTree()));

        ClearWorkspace();
    }

    // Publishes a one-project, one-TFM workspace whose single compilation parses FilePath and
    // carries the given fidelity flag, so ProjectHasApproximateTfmReferences(BoundTree()) resolves
    // it via ProjectCompilationsContaining.
    private static void PublishWorkspaceWith(
        bool referencesAreApproximate)
    {
        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    [
                        BoundTree()
                    ]);

        var projectCompilation
            = ProjectCompilationFactory
                .Of(
                    cSharpCompilation,
                    "/repo/P.csproj",
                    new TargetFramework(
                        "netstandard2.0"),
                    referencesAreApproximate);

        WorkspaceModel workspaceModel
            = new(
                Compilations: [
                    projectCompilation
                ],
                FormattingScope: [],
                Universe: []);

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: workspaceModel,
                workspaceFingerprint: "fp");
    }

    private static void ClearWorkspace()
        => SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

    [Fact]
    public void True_When_Any_Tfm_Has_Approximate_Host_Fallback_References()
    {
        // The file's project has a host-fallback TFM (e.g. a netstandard2.0 modelled against
        // net11's annotated TPA): the floor fires so the nullable-sensitive removal rules keep
        // every `!` (the MoreLINQ fix).
        PublishWorkspaceWith(
            referencesAreApproximate: true);

        Assert
            .True(
                SemanticModelProvider
                    .ProjectHasApproximateTfmReferences(
                        BoundTree()));

        ClearWorkspace();
    }
}
