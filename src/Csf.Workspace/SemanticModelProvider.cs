using System.Linq;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Workspace;

/// <summary>
/// Supplies a <see cref="SemanticModel"/> for a syntax tree, used by the semantic
/// rewriters (spec § 4.12, mega-pass 1) when the formatter runs in workspace mode.
/// </summary>
public static class SemanticModelProvider
{
    // The currently-loaded WorkspaceModel for the run. Each async context sees its
    // own value: ExecutionContext propagation across await / Task.Run gives child
    // tasks the parent's value, but concurrent unrelated contexts (e.g. the
    // multi-workspace daemon serving two requests for different workspaces) get
    // isolated values. The WorkspaceModel itself is immutable. See #207 M1 design
    // doc § 2.2 / § 3.6 for the architectural argument.
    private static readonly AsyncLocal<WorkspaceModel?> ActiveWorkspace
        = new();

    // The fingerprint of the workspace's input file set, captured at the same moment
    // the model itself was published. Read by Csf.Cli.FormatRunner when a cross-file
    // rewriter is enabled (see FormatCache L1 spec). Same AsyncLocal scoping as
    // ActiveWorkspace — set + cleared together via SetActiveWorkspace.
    private static readonly AsyncLocal<string?> ActiveWorkspaceFingerprint
        = new();

    // Whether the active workspace folded any SDK-pre-emitted generated trees into a
    // project compilation (#150). Read by Csf.Cli.FormatRunner: when true, an IntraFile
    // rule's output can depend on a generated tree, so the per-file cache key must fold
    // in CurrentWorkspaceFingerprint (which covers the generated files) even with no
    // cross-file rule enabled. Same AsyncLocal scoping as ActiveWorkspace — set + cleared
    // together via SetActiveWorkspace.
    private static readonly AsyncLocal<bool> ActiveWorkspaceHasGeneratedTrees
        = new();

    // Whether the active workspace loaded fully sound — every project, reference, and
    // partial resolved (WorkspaceModel.IsFullySound). Read by the unused_private_member
    // rule: a removal acting on absence-of-usage is only safe on a complete picture, so a
    // Degraded/Failed workspace (an unloaded project could reference the member) skips all
    // removal. Same AsyncLocal scoping as ActiveWorkspace — set + cleared together via
    // SetActiveWorkspace; defaults false so the clear call and any non-workspace caller
    // treat the workspace as NOT sound (fail-safe: no removal).
    private static readonly AsyncLocal<bool> ActiveWorkspaceIsFullySound
        = new();

    /// <summary>
    /// One long-lived compilation carrying the (already decoded) platform references.
    /// Each request swaps its single syntax tree in rather than building a fresh
    /// compilation, so Roslyn decodes the BCL reference-assembly symbols once per
    /// process instead of once per request — the dominant per-file cost.
    /// </summary>
    /// <remarks>
    /// Safe to use from multiple threads without a lock: <see cref="CSharpCompilation"/>
    /// is immutable, so <see cref="ForSingleTree"/>'s
    /// <c>RemoveAllSyntaxTrees().AddSyntaxTrees(tree)</c> returns a fresh derived
    /// compilation snapshot per call rather than mutating this shared instance. The
    /// <see cref="Lazy{T}"/> itself is initialised once and never reassigned, so
    /// concurrent callers (e.g. the CLI's parallel formatting loop) share the base
    /// compilation with no data race.
    /// </remarks>
    private static readonly Lazy<CSharpCompilation> SharedCompilation
        = new(
            FileSetCompilation.CreateEmpty);

    /// <summary>
    /// The fingerprint of the currently-active workspace's input file set, or
    /// <c>null</c> when no workspace has been published. Updated together with
    /// <see cref="SetActiveWorkspace"/>. The two <c>AsyncLocal.Value</c> writes are NOT
    /// atomic together; the format loop's calling pattern (publish-once →
    /// parallel work → clear-once) is what makes the read of this property
    /// consistent with the workspace observed by <see cref="ForSingleTree"/>.
    /// </summary>
    public static string? CurrentWorkspaceFingerprint
        => ActiveWorkspaceFingerprint
            .Value;

    /// <summary>
    /// Whether the currently-active workspace contributed any SDK-pre-emitted generated
    /// trees (#150) — set together with <see cref="SetActiveWorkspace"/>. When <c>true</c>,
    /// <see cref="Csf.Cli.FormatRunner"/> folds <see cref="CurrentWorkspaceFingerprint"/>
    /// into the per-file cache key even with no cross-file rule enabled, so a regenerated
    /// <c>obj/.../generated/**</c> busts the cache. <c>false</c> when no workspace is
    /// published, keeping the unconfigured/no-generated-trees cache key byte-identical to
    /// today.
    /// </summary>
    public static bool CurrentWorkspaceHasGeneratedTrees
        => ActiveWorkspaceHasGeneratedTrees
            .Value;

    /// <summary>
    /// Whether the currently-active workspace loaded fully sound
    /// (<see cref="WorkspaceModel.IsFullySound"/>) — set together with
    /// <see cref="SetActiveWorkspace"/>. The <c>unused_private_member</c> rule consults
    /// this: it removes a private member only on a complete picture, so a Degraded/Failed
    /// workspace (or single-file mode) reads <c>false</c> and no removal fires. <c>false</c>
    /// when no workspace is published, keeping single-file/no-workspace runs no-op for the
    /// rule.
    /// </summary>
    public static bool CurrentWorkspaceIsFullySound
        => ActiveWorkspaceIsFullySound
            .Value;

    /// <summary>
    /// Whether the active workspace permits <paramref name="feature"/> in
    /// <paramref name="filePath"/> — its effective C# version is high enough across
    /// every project that compiles it. Returns <c>true</c> when no workspace is active
    /// (single-file mode) or the file is not in the loaded set, so the caller keeps
    /// csf's default behaviour.
    /// </summary>
    public static bool Allows(
        LanguageFeature feature,
        string filePath)
    {
        var workspaceModel
            = ActiveWorkspace
                .Value;

        return workspaceModel is null || workspaceModel.Allows(feature, filePath);
    }

    /// <summary>
    /// Builds a <see cref="SemanticModel"/> for a single tree. When a workspace
    /// has been published via <see cref="SetActiveWorkspace"/> and that
    /// workspace contains the tree's file, the returned model is bound against
    /// the workspace's per-file compilation (with all project references) — so
    /// rewriters can resolve symbols from referenced assemblies (e.g.
    /// <c>NSubstitute.Arg.Is</c>, custom test fixtures). Otherwise the model
    /// uses the BCL-only fallback compilation.
    /// </summary>
    /// <remarks>
    /// The supplied <paramref name="tree"/> may differ from the workspace's
    /// original syntax tree for the same file path — the pre-pass parameter
    /// reorder rewrites text before this point. <see cref="CSharpCompilation.ReplaceSyntaxTree"/>
    /// swaps the workspace's stored tree for the caller's tree so the returned
    /// model is bound to the EXACT tree the caller will pass to subsequent
    /// rewriters.
    /// </remarks>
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

        var compilation
            = SharedCompilation
                .Value
                .RemoveAllSyntaxTrees()
                .AddSyntaxTrees(
                    tree);

        return compilation
            .GetSemanticModel(
                tree);
    }

    // The per-file model from the active workspace, or null when no workspace is
    // active, no compilation contains the file, or the workspace's tree for the
    // file has the same identity as the caller's (the pre-pass did not rewrite
    // it). For a pre-pass-rewritten tree we swap it into the workspace's
    // compilation so the model binds to the NEW tree but keeps the full
    // reference set.
    private static SemanticModel? TryWorkspaceModel(
        SyntaxTree tree)
    {
        var workspaceModel
            = ActiveWorkspace
                .Value;

        if (workspaceModel is null)
        {
            return null;
        }

        var filePath
            = tree
                .FilePath;

        if (string.IsNullOrEmpty(filePath))
        {
            return null;
        }

        var projectCompilations
            = workspaceModel
                .ProjectCompilationsContaining(
                    filePath);

        if (projectCompilations.Count == 0)
        {
            return null;
        }

        // Deterministic by Compilations ordering. A file in a non-linked,
        // single-targeting project has exactly one entry; multi-targeting or
        // linked files take the first.
        var projectCompilation
            = projectCompilations[0];

        var syntaxTree
            = projectCompilation
                .SyntaxTreeFor(
                    filePath);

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

        var cSharpCompilation
            = projectCompilation
                .Compilation
                .ReplaceSyntaxTree(
                    syntaxTree,
                    tree);

        return cSharpCompilation
            .GetSemanticModel(
                tree);
    }

    /// <summary>
    /// Builds a <see cref="SemanticModel"/> for a single tree under an explicit
    /// <paramref name="nullableContextOptions"/>, bypassing both the active workspace and the
    /// cached BCL-only fallback. Used by tests that must exercise the nullable-AWARE path —
    /// the production fallback (<see cref="ForSingleTree(SyntaxTree)"/>) is nullable-disabled,
    /// matching <see cref="FileSetCompilation.CreateEmpty"/>, while the real per-project
    /// nullable context comes from the project loader.
    /// </summary>
    public static SemanticModel ForSingleTree(
        NullableContextOptions nullableContextOptions,
        SyntaxTree tree)
    {
        var cSharpCompilation
            = FileSetCompilation.Create(
                [
                    tree
                ],
                nullableContextOptions);

        return cSharpCompilation
            .GetSemanticModel(
                tree);
    }

    /// <summary>
    /// Records the workspace the current run loaded so subsequent
    /// <see cref="ForSingleTree"/> calls bind syntax trees against the project's
    /// full reference set (project refs, NuGet packages, etc.) instead of the
    /// BCL-only fallback. Pass <c>null</c> to clear at the end of a run.
    /// <paramref name="hasGeneratedTrees"/> publishes
    /// <see cref="CurrentWorkspaceHasGeneratedTrees"/> (from
    /// <see cref="WorkspaceModel.HasGeneratedTrees"/>); it defaults to <c>false</c> so
    /// the clear call and any caller that does not load a workspace stay byte-identical.
    /// <paramref name="isFullySound"/> publishes
    /// <see cref="CurrentWorkspaceIsFullySound"/> (from
    /// <see cref="WorkspaceModel.IsFullySound"/>); it also defaults to <c>false</c> so the
    /// clear call and single-file mode read NOT sound (the <c>unused_private_member</c> rule
    /// then no-ops).
    /// </summary>
    /// <remarks>
    /// Backed by <see cref="AsyncLocal{T}"/> so each async context (one-shot CLI run,
    /// or one daemon request) gets its own value. ExecutionContext propagation gives
    /// child tasks the parent's value automatically — the one-shot CLI's "set once,
    /// parallel children read" pattern keeps working — but unrelated concurrent
    /// contexts (the multi-workspace daemon's concurrent requests) stay isolated.
    /// Threading the workspace through every rewriter would be invasive without
    /// further benefit.
    /// </remarks>
    public static void SetActiveWorkspace(
        WorkspaceModel? workspace,
        string? workspaceFingerprint,
        bool hasGeneratedTrees = false,
        bool isFullySound = false)
    {
        ActiveWorkspace
            .Value
            = workspace;

        ActiveWorkspaceFingerprint
            .Value
            = workspaceFingerprint;

        ActiveWorkspaceHasGeneratedTrees
            .Value
            = hasGeneratedTrees;

        ActiveWorkspaceIsFullySound
            .Value
            = isFullySound;
    }
}
