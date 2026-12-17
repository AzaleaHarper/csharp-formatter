using System.Runtime.CompilerServices;
using Csf.Layout.Rewriters.Semantic;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace;

/// <summary>
/// Supplies a <see cref="SemanticModel"/> for a syntax tree, used by the semantic
/// rewriters (spec § 12) when the formatter runs in workspace mode.
/// </summary>
public static class SemanticModelProvider
{
    // AsyncLocal rather than static: a child task inherits its parent's workspace, while
    // the daemon's concurrent requests for different workspaces stay apart. The three are
    // set and cleared together by SetActiveWorkspace.
    private static readonly AsyncLocal<WorkspaceModel?> ActiveWorkspace
        = new();

    // Null means "not computed", under which the unused_private_member rule runs its full
    // per-file path; a non-null set lets it skip a file absent from the set.
    private static readonly AsyncLocal<IReadOnlySet<string>?>
        ActiveWorkspaceDeadCandidateFiles
            = new();

    // Defaults to false, so outside a workspace the unused_private_member rule removes
    // nothing: a removal on absence of usage is safe only on a complete picture.
    private static readonly AsyncLocal<bool> ActiveWorkspaceIsFullySound
        = new();

    // Each lone-file request swaps its tree into this compilation rather than building one,
    // so the BCL reference assemblies are decoded once per process, not once per file.
    // CSharpCompilation is immutable, so the swap derives a new compilation and concurrent
    // callers share this one without a lock.
    private static readonly Lazy<CSharpCompilation> SharedCompilation
        = new(
            FileSetCompilation.CreateEmpty);

    // Keyed on the immutable model, so a warm session pays the walk once.
    private static readonly ConditionalWeakTable<
        WorkspaceModel,
        Lazy<IReadOnlySet<string>>>
            WorkspaceStringValues
                = new();

    /// <summary>
    /// The files whose project compilation holds an <c>unused_private_member</c> removal
    /// candidate, so the rule skips its whole-compilation work on a file absent from the set;
    /// <c>null</c> when not computed (a lone file, an unsound workspace), under which the rule
    /// runs its full per-file path.
    /// </summary>
    public static IReadOnlySet<string>? CurrentWorkspaceDeadCandidateFiles
        => ActiveWorkspaceDeadCandidateFiles
            .Value;

    /// <summary>
    /// Whether the active workspace loaded fully sound (<see cref="WorkspaceModel.IsFullySound"/>);
    /// <c>false</c> with no workspace. The <c>unused_private_member</c> rule removes a member
    /// only on a complete picture, since an unloaded project could reference it.
    /// </summary>
    public static bool CurrentWorkspaceIsFullySound
        => ActiveWorkspaceIsFullySound
            .Value;

    /// <summary>
    /// The value of every string literal in every compilation of the currently-active workspace
    /// (<see cref="StringLiteralValues"/>), or <c>null</c> when no workspace is published.
    /// Computed once per <see cref="WorkspaceModel"/>, on the first request: the
    /// <c>unused_private_member</c> rule asks only when it weighs a removal, and keeps a private
    /// member one of these names, as reflection from another project of the run (a test's
    /// <c>GetMethod("Secret")</c>) uses it by name.
    /// </summary>
    public static IReadOnlySet<string>? CurrentWorkspaceStringValues
        => ActiveWorkspace
            .Value is { } workspace
            ? WorkspaceStringValues
                .GetValue(
                    workspace,
                    workspaceModel =>
                        new Lazy<IReadOnlySet<string>>(
                            () =>
                                StringLiteralValues
                                    .In(
                                        workspaceModel
                                            .Compilations
                                            .SelectMany(
                                                projectCompilation =>
                                                    projectCompilation
                                                        .Compilation
                                                        .SyntaxTrees))))
                .Value
            : null;

    /// <summary>
    /// The file's <see cref="SemanticModel"/> in every compilation of its project, element 0
    /// being the one <see cref="ForSingleTree(SyntaxTree)"/> returns. A removal rule strips a
    /// node only when it is redundant under every target framework. Outside a workspace, or
    /// for a file not in the loaded set, the list holds the one fallback model.
    /// </summary>
    /// <remarks>
    /// Each model is bound to <paramref name="boundTree"/>, which the pre-pass may have
    /// rewritten since the compilation was built; a compilation at another C# version binds
    /// the text parsed again at its own (<see cref="CompilationVersion"/>).
    /// </remarks>
    public static IReadOnlyList<SemanticModel> AllModelsForTree(
        SyntaxTree boundTree)
    {
        var projectCompilations
            = WorkspaceCompilationsContaining(
                boundTree);

        if (projectCompilations is null)
        {
            return [
                ForSingleTree(
                    boundTree)
            ];
        }

        List<SemanticModel> models
            = new(
                projectCompilations.Count);

        foreach (ProjectCompilation projectCompilation in projectCompilations)
        {
            AddBoundModel(
                models,
                projectCompilation,
                boundTree);
        }

        return models.Count > 0
            ? models
            : [
                ForSingleTree(
                    boundTree)
            ];
    }

    private static void AddBoundModel(
        List<SemanticModel> models,
        ProjectCompilation projectCompilation,
        SyntaxTree tree)
    {
        var semanticModel
            = BindInProjectCompilation(
                projectCompilation,
                tree);

        if (semanticModel is null)
        {
            return;
        }

        models
            .Add(
                semanticModel);
    }

    /// <summary>
    /// Whether every project that compiles <paramref name="filePath"/> has a C# version that
    /// allows <paramref name="feature"/>; <c>true</c> with no workspace or for a file not in
    /// the loaded set.
    /// </summary>
    public static bool Allows(
        LanguageFeature feature,
        string filePath)
    {
        var workspaceModel
            = ActiveWorkspace
                .Value;

        return workspaceModel is null
            || workspaceModel
                .Allows(
                    feature,
                    filePath);
    }

    /// <summary>
    /// The model for one tree: bound in the active workspace's compilation of the file, with
    /// the project's references, when there is one, else in the BCL-only fallback. The pre-pass
    /// may have rewritten the tree since the compilation was built, so the compilation's own
    /// tree is swapped out for the caller's and the model binds the exact tree the rewriters
    /// get.
    /// </summary>
    public static SemanticModel ForSingleTree(
        SyntaxTree tree)
    {
        var semanticModel
            = TryWorkspaceModel(
                tree);

        if (semanticModel is not null)
        {
            return semanticModel;
        }

        var cSharpCompilation
            = SharedCompilation
                .Value
                .RemoveAllSyntaxTrees()
                .AddSyntaxTrees(
                    tree);

        return cSharpCompilation
            .GetSemanticModel(
                tree);
    }

    private static SemanticModel? TryWorkspaceModel(
        SyntaxTree tree)
    {
        var projectCompilations
            = WorkspaceCompilationsContaining(
                tree);

        if (projectCompilations is null)
        {
            return null;
        }

        // A multi-targeting project or a linked file has several; the first, in model order,
        // keeps the choice deterministic.
        return BindInProjectCompilation(
            projectCompilations[0],
            tree);
    }

    // A compilation holds trees of one C# version only, so a rewritten tree is swapped in at
    // the compilation's version (CompilationVersion).
    private static SemanticModel? BindInProjectCompilation(
        ProjectCompilation projectCompilation,
        SyntaxTree tree)
    {
        var syntaxTree
            = projectCompilation
                .SyntaxTreeFor(
                    tree.FilePath);

        if (syntaxTree is null)
        {
            return null;
        }

        if (syntaxTree == tree)
        {
            return projectCompilation
                .Compilation
                .GetSemanticModel(
                    tree);
        }

        return CompilationVersion
            .ModelFor(
                projectCompilation.Compilation,
                syntaxTree,
                tree);
    }

    /// <summary>
    /// The model for one tree under an explicit <paramref name="nullableContextOptions"/>,
    /// outside any workspace: the fallback of <see cref="ForSingleTree(SyntaxTree)"/> is
    /// nullable-disabled, and tests of nullable flow state need more.
    /// </summary>
    public static SemanticModel ForSingleTree(
        NullableContextOptions nullableContextOptions,
        SyntaxTree tree)
    {
        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    nullableContextOptions,
                    [
                        tree
                    ]);

        return cSharpCompilation
            .GetSemanticModel(
                tree);
    }

    /// <summary>
    /// The C# language version of the compilation <see cref="ForSingleTree"/> binds
    /// <paramref name="filePath"/> in, or <c>null</c> when no workspace is active or no compilation
    /// holds the file. A caller parses the file at it, so the tree it binds carries the project's
    /// version: Roslyn binds a tree swapped into a compilation at the tree's OWN version, whatever
    /// the compilation's other trees were parsed at.
    /// </summary>
    public static LanguageVersion? LanguageVersionFor(
        string filePath)
        => (WorkspaceCompilationsContaining(
            filePath)
            ?[0]
            .SyntaxTreeFor(
                filePath)
            ?.Options as CSharpParseOptions)
            ?.LanguageVersion;

    /// <summary>
    /// Whether any compilation of the file's project has
    /// <see cref="ProjectCompilation.ReferencesAreApproximate"/>: a nullable-sensitive removal
    /// rule then cannot prove a node redundant under that framework, so it strips nothing in
    /// the file. <c>false</c> with no workspace or for a file not in the loaded set.
    /// </summary>
    public static bool ProjectHasApproximateTfmReferences(
        SyntaxTree boundTree)
    {
        var projectCompilations
            = WorkspaceCompilationsContaining(
                boundTree);

        return projectCompilations is not null
            && projectCompilations
                .Any(
                    projectCompilation =>
                        projectCompilation
                            .ReferencesAreApproximate);
    }

    private static IReadOnlyList<ProjectCompilation>? WorkspaceCompilationsContaining(
        SyntaxTree tree)
        => WorkspaceCompilationsContaining(tree.FilePath);

    // Null rather than empty when nothing holds the file, so callers fall back in one test.
    private static IReadOnlyList<ProjectCompilation>? WorkspaceCompilationsContaining(
        string? filePath)
    {
        var workspaceModel
            = ActiveWorkspace
                .Value;

        if (workspaceModel is null)
        {
            return null;
        }

        if (string.IsNullOrEmpty(filePath))
        {
            return null;
        }

        var projectCompilations
            = workspaceModel
                .ProjectCompilationsContaining(
                    filePath);

        return projectCompilations.Count > 0
            ? projectCompilations
            : null;
    }

    /// <summary>
    /// Publishes the workspace the run loaded to this async context, so the rewriters bind
    /// against the projects' references without the workspace being threaded through every
    /// one of them; <c>null</c> clears it at the end of the run.
    /// </summary>
    public static void SetActiveWorkspace(
        WorkspaceModel? workspace,
        IReadOnlySet<string>? deadCandidateFiles = null,
        bool isFullySound = false)
    {
        ActiveWorkspace
            .Value
            = workspace;

        ActiveWorkspaceIsFullySound
            .Value
            = isFullySound;

        ActiveWorkspaceDeadCandidateFiles
            .Value
            = deadCandidateFiles;
    }
}
