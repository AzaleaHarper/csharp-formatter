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

    // The currently-loaded WorkspaceModel for the run. Set once by the CLI when
    // the pre-pass loads the workspace; left null when running file-only (no
    // workspace). The reference is published via Volatile.Write so the parallel
    // format loop sees it consistently. The WorkspaceModel itself is immutable.
    private static WorkspaceModel? _activeWorkspace;

    /// <summary>
    /// Whether the active workspace permits upgrading <paramref name="filePath"/>'s
    /// block namespaces to file-scoped form (effective C# language version ≥ 10
    /// across every project that compiles it). Returns <c>true</c> when no
    /// workspace is active (single-file mode) or the file is not in the loaded
    /// set — the caller then keeps csf's default behaviour.
    /// </summary>
    public static bool AllowsFileScopedNamespaces(
        string filePath)
    {
        var workspaceModel
            = System
                .Threading
                .Volatile
                .Read(
                    ref _activeWorkspace);

        return workspaceModel is null || workspaceModel.AllowsFileScopedNamespaces(filePath);
    }

    /// <summary>
    /// Whether the active workspace permits emitting newlines inside non-verbatim
    /// interpolation holes in <paramref name="filePath"/> (effective C# language
    /// version ≥ 11 across every project that compiles it). Returns <c>true</c> when
    /// no workspace is active or the file is not loaded.
    /// </summary>
    public static bool AllowsNewlinesInInterpolations(
        string filePath)
    {
        var workspaceModel
            = System
                .Threading
                .Volatile
                .Read(
                    ref _activeWorkspace);

        return workspaceModel is null || workspaceModel.AllowsNewlinesInInterpolations(filePath);
    }

    /// <summary>
    /// Whether the active workspace permits the negated constant pattern <c>is not null</c>
    /// in <paramref name="filePath"/> (effective C# language version ≥ 9 across every
    /// project that declares it). Returns <c>true</c> when no workspace is active or the
    /// file is not loaded.
    /// </summary>
    public static bool AllowsNotPattern(
        string filePath)
    {
        var workspaceModel
            = System
                .Threading
                .Volatile
                .Read(
                    ref _activeWorkspace);

        return workspaceModel is null || workspaceModel.AllowsNotPattern(filePath);
    }

    /// <summary>
    /// Whether the active workspace permits converting strings in
    /// <paramref name="filePath"/> to raw string literals (effective C#
    /// language version ≥ 11 across every project that compiles it). Returns
    /// <c>true</c> when no workspace is active or the file is not loaded.
    /// </summary>
    public static bool AllowsRawStringLiterals(
        string filePath)
    {
        var workspaceModel
            = System
                .Threading
                .Volatile
                .Read(
                    ref _activeWorkspace);

        return workspaceModel is null || workspaceModel.AllowsRawStringLiterals(filePath);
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
            = System
                .Threading
                .Volatile
                .Read(
                    ref _activeWorkspace);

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
    /// Records the workspace the current run loaded so subsequent
    /// <see cref="ForSingleTree"/> calls bind syntax trees against the project's
    /// full reference set (project refs, NuGet packages, etc.) instead of the
    /// BCL-only fallback. Pass <c>null</c> to clear at the end of a run.
    /// </summary>
    /// <remarks>
    /// Static state is appropriate because csf is a one-shot CLI per process and
    /// the workspace is immutable for the run. Threading it through every
    /// rewriter would be invasive without further benefit.
    /// </remarks>
    public static void SetActiveWorkspace(
        WorkspaceModel? workspace)
        => System
            .Threading
            .Volatile
            .Write(
                ref _activeWorkspace,
                workspace);
}
