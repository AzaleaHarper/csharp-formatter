using System.Runtime.CompilerServices;
using Csf.Layout.Rewriters.Semantic;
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

    // The file paths whose project compilation holds an unused_private_member removal candidate
    // (ProjectDeadCandidateAnalysis), computed ONCE over the stable project compilations, or null
    // when not computed (single-file mode, a non-sound workspace, or no workspace). Read by the
    // unused_private_member rule: a file ABSENT from a NON-null set holds nothing removable, so the
    // rule short-circuits its whole-compilation reachability/diagnostic work (the O(files²) cost).
    // A NULL set means "unknown" → the rule runs its full per-file path, so no regression. Same
    // AsyncLocal scoping as ActiveWorkspace — set + cleared together via SetActiveWorkspace; defaults
    // null so the clear call and any non-workspace caller leave the rule on its full path.
    private static readonly AsyncLocal<IReadOnlySet<string>?>
        ActiveWorkspaceDeadCandidateFiles
            = new();

    // The types whose serialized member order the active workspace can observe
    // (SerializedTypeOrder), keyed by MemberOrderKey with the reason, or null when no workspace
    // is loaded. Read by Csf.Cli.FormatRunner and handed to the per-file member reorder, which
    // keeps those types' serialized members in the order written. Same AsyncLocal scoping as
    // ActiveWorkspace — set + cleared together via SetActiveWorkspace.
    private static readonly AsyncLocal<IReadOnlyDictionary<string, string>?>
        ActiveWorkspaceKeptMemberOrderTypes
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

    // The string values of each workspace's compilations, computed once per model on the first
    // request (CurrentWorkspaceStringValues). Keyed on the immutable model, so the daemon's warm
    // session pays the walk once.
    private static readonly ConditionalWeakTable<
        WorkspaceModel,
        Lazy<IReadOnlySet<string>>>
            WorkspaceStringValues
                = new();

    /// <summary>
    /// The file paths whose project compilation holds an <c>unused_private_member</c> removal
    /// candidate — a <c>CS0169</c>/<c>CS0414</c> field or a reachability-dead private method — set
    /// together with <see cref="SetActiveWorkspace"/> from <c>ProjectDeadCandidateAnalysis</c>. A
    /// file ABSENT from a NON-null set holds nothing removable, so the rule short-circuits its
    /// whole-compilation work. <c>null</c> means the set was not computed (single-file mode, a
    /// non-sound workspace, or no workspace) — the rule then runs its full per-file path, byte-
    /// identical to before this optimization.
    /// </summary>
    public static IReadOnlySet<string>? CurrentWorkspaceDeadCandidateFiles
        => ActiveWorkspaceDeadCandidateFiles
            .Value;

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
    /// The types whose serialized member order the active workspace can observe, keyed by
    /// <see cref="Csf.Layout.Rewriters.MemberOrderKey"/> with the reason (see
    /// <see cref="SerializedTypeOrder"/>), or null when no workspace is loaded.
    /// </summary>
    public static IReadOnlyDictionary<string, string>?
        CurrentWorkspaceKeptMemberOrderTypes
            => ActiveWorkspaceKeptMemberOrderTypes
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
    /// The file's <see cref="SemanticModel"/> in EVERY one of its project's TFM compilations,
    /// newest-first — element 0 is exactly the model <see cref="ForSingleTree(SyntaxTree)"/>
    /// returns (the bound/primary model), and the remaining elements are the other TFMs' models
    /// for the same file. Used by the multi-TFM removal-safety fold (spec § 6): a removal rule
    /// strips a node only when it is redundant under <em>all</em> these models. For a single-TFM
    /// project, the no-workspace single-file path, or a file not in the loaded set, the list has
    /// exactly ONE element (today's bound model), so the fold is byte-identical to the single-model
    /// behaviour there.
    /// </summary>
    /// <remarks>
    /// <see cref="Csf.Layout"/> cannot reference <see cref="Csf.Workspace"/>, so the rules consume
    /// this as <see cref="IReadOnlyList{T}"/> of the Roslyn <see cref="SemanticModel"/> — not a
    /// workspace type. Each model is bound to <paramref name="boundTree"/> (its TFM compilation's
    /// stored tree for the file swapped out for <paramref name="boundTree"/>), matching
    /// <see cref="ForSingleTree(SyntaxTree)"/>'s pre-pass-rewritten-tree handling. A TFM whose
    /// compilation reads at another C# version than <paramref name="boundTree"/> was parsed at
    /// binds its text parsed again at that version (<see cref="CompilationVersion"/>).
    /// </remarks>
    public static IReadOnlyList<SemanticModel> AllModelsForTree(
        SyntaxTree boundTree)
    {
        var projectCompilations
            = WorkspaceCompilationsContaining(
                boundTree);

        if (projectCompilations is null)
        {
            // No workspace, no file path, or the file is not in the loaded set: fall back to the
            // single (BCL-fallback or primary) model so element 0 is always today's bound model.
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

        // Defensive: if the file resolved to no model in any compilation (every SyntaxTreeFor
        // returned null), keep element 0 as today's bound model rather than returning empty.
        return models.Count > 0
            ? models
            : [
                ForSingleTree(
                    boundTree)
            ];
    }

    // Binds <paramref name="tree"/> in <paramref name="projectCompilation"/>, appending the
    // resulting model to <paramref name="models"/> when the compilation actually parses the file.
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

        return workspaceModel is null
            || workspaceModel
                .Allows(
                    feature,
                    filePath);
    }

    /// <summary>
    /// Whether <paramref name="filePath"/>'s formatted output can depend on the multi-TFM
    /// removal-safety machinery (spec § 6) — i.e. it is parsed under more than one TFM compilation
    /// (its <see cref="AllModelsForTree"/> would carry extra models) OR any of its TFM compilations
    /// resolved to APPROXIMATE host-fallback references (the floor engages). When <c>true</c> the
    /// nullable-sensitive removal rules' decision for the file depends on the workspace's TFM/fidelity
    /// environment, so <see cref="Csf.Cli.FormatRunner"/> must fold
    /// <see cref="CurrentWorkspaceFingerprint"/> into the per-file cache key (Finding 1) — the
    /// fingerprint now captures that environment via the per-project shape entries
    /// (<see cref="WorkspaceModel.AllFileEntries"/>). <c>false</c> for a single-TFM accurate project,
    /// the no-workspace single-file path, or a file not in the loaded set — keeping the cache key
    /// byte-identical to today there.
    /// </summary>
    /// <remarks>
    /// Path-based (not tree-based) so the cache-key gate can call it BEFORE parsing the file: a file's
    /// TFM set and per-TFM fidelity are properties of its path within the workspace, independent of
    /// its content. Threaded to <see cref="Csf.Layout"/> as a single bool the same way the existing
    /// per-file workspace gates are.
    /// </remarks>
    public static bool FileOutputDependsOnTfmRemovalSafety(
        string filePath)
    {
        var projectCompilations
            = WorkspaceCompilationsContaining(
                filePath);

        if (projectCompilations is null)
        {
            return false;
        }

        return projectCompilations.Count > 1
            || projectCompilations
                .Any(
                    projectCompilation =>
                        projectCompilation
                            .ReferencesAreApproximate);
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

    // The per-file model from the active workspace, or null when no workspace is
    // active, no compilation contains the file, or the workspace's tree for the
    // file has the same identity as the caller's (the pre-pass did not rewrite
    // it). For a pre-pass-rewritten tree we swap it into the workspace's
    // compilation so the model binds to the NEW tree but keeps the full
    // reference set.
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

        // Deterministic by Compilations ordering. A file in a non-linked,
        // single-targeting project has exactly one entry; multi-targeting or
        // linked files take the first.
        return BindInProjectCompilation(
            projectCompilations[0],
            tree);
    }

    // The model for <paramref name="tree"/> in one TFM's compilation, or null when that
    // compilation has no tree for the file. When the compilation's stored tree is the SAME
    // identity as the caller's (no pre-pass rewrite) the model binds directly; otherwise the
    // stored tree is swapped out for the caller's so the model binds to the NEW tree while
    // keeping the compilation's full reference set, read at the compilation's C# version: a
    // compilation holds trees of one version only (see CompilationVersion).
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
            .SyntaxTreeFor(filePath)
            ?.Options as CSharpParseOptions)
            ?.LanguageVersion;

    /// <summary>
    /// Whether ANY of <paramref name="boundTree"/>'s project's per-TFM compilations was built
    /// against APPROXIMATE host-fallback references (net11's annotated TPA standing in for the
    /// TFM's real facade — see <see cref="ProjectCompilation.ReferencesAreApproximate"/>). When
    /// <c>true</c>, csf cannot prove a nullable-sensitive node is redundant under the unmodelable
    /// TFM, so the nullable-sensitive removal rules (<c>RedundantNullForgiving</c> now;
    /// <c>RedundantCast</c> later) must NOT strip — the multi-TFM removal-safety floor (spec § 6;
    /// see <see cref="WorkspaceModel.IsFullySound"/> for the analogous nullable-INDEPENDENT gate).
    /// Returns <c>false</c> for a single-TFM <c>net{N}</c> project, the no-workspace single-file
    /// path, or a file not in the loaded set — keeping those paths byte-identical.
    /// </summary>
    /// <remarks>
    /// A single bool is threaded to <see cref="Csf.Layout"/> (which cannot reference
    /// <see cref="Csf.Workspace"/>) the same way <c>workspaceIsFullySound</c> and the per-TFM
    /// models already are. The gate is intentionally conservative across the WHOLE project: if
    /// the project has even one host-fallback TFM, the rules cannot trust their redundancy proof
    /// for the file under that TFM, so they keep the suppression. A false-negative (a kept-but-
    /// redundant <c>!</c>) is safe; a false-positive (a wrongly-stripped load-bearing <c>!</c>)
    /// is a net-new build break.
    /// </remarks>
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

    // The active workspace's per-file compilations for the tree's file (newest-first), or null
    // when no workspace is active, the tree has no file path, or no compilation contains the file.
    private static IReadOnlyList<ProjectCompilation>? WorkspaceCompilationsContaining(
        SyntaxTree tree)
        => WorkspaceCompilationsContaining(tree.FilePath);

    // The active workspace's per-file compilations for <paramref name="filePath"/> (newest-first),
    // or null when no workspace is active, the path is empty, or no compilation contains the file.
    // Path-based core: the multi-TFM cache-key gate (FormatRunner Finding 1) calls this BEFORE the
    // file is parsed, since multi-TFM-ness / host-fallback fidelity is a property of the file's path
    // within the workspace, not of its content.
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
        IReadOnlySet<string>? deadCandidateFiles = null,
        bool hasGeneratedTrees = false,
        bool isFullySound = false,
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes = null)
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

        ActiveWorkspaceDeadCandidateFiles
            .Value
            = deadCandidateFiles;

        ActiveWorkspaceKeptMemberOrderTypes
            .Value
            = keptMemberOrderTypes;
    }
}
