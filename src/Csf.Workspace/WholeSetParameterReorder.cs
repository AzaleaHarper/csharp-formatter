using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Whole-file-set parameter-reorder pre-pass. Parameter reordering is unsound per-file:
/// a reordered method's callers in <em>other</em> files go stale and the code stops
/// compiling. This pass makes reordering a whole-set operation — across every file in
/// one format invocation it reorders parameter declarations <em>and</em> rewrites every
/// call site in that set to match.
/// </summary>
/// <remarks>
/// <para>
/// It runs once per format invocation, before the per-file pipeline. It parses every
/// target <c>.cs</c> file, builds one <see cref="CSharpCompilation"/> over all the
/// trees (<see cref="FileSetCompilation"/>), and resolves symbols across the whole set.
/// </para>
/// <para>
/// SAFETY GATE. A method's parameters are reordered ONLY IF every reference to it across
/// the entire set can be resolved. If any reference cannot be confidently rewritten — a
/// method group used as a delegate, a <c>nameof</c>, dynamic dispatch, an unresolved
/// symbol — the method is skipped entirely: its declaration and all its calls are left
/// untouched. Correctness over coverage; the formatted set must always compile (callers
/// outside the set are the accepted breaking change).
/// </para>
/// <para>
/// CANONICAL ORDER. Every reorderable parameter is sorted — the required group
/// alphabetised, the optional group alphabetised, <c>CancellationToken</c> last (see
/// <c>Csf.Layout.Rewriters.Semantic.ParameterReorder</c>). A contiguous all-positional
/// call site is rewritten as a positional permutation; any other shape (mixed
/// named+positional, omitted optionals) is rewritten by converting the affected
/// arguments to named form so the call still binds identically.
/// </para>
/// </remarks>
public static class WholeSetParameterReorder
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRewrites
        = new Dictionary<string, string>();

    /// <summary>
    /// Runs the whole-set parameter reorder over <paramref name="files"/> and returns
    /// every file's (possibly rewritten) text. Files whose text is unchanged carry
    /// <see cref="FileText.Changed"/> = <c>false</c>. A file that fails to parse is
    /// returned unchanged — the per-file pipeline reports its parse error.
    /// </summary>
    public static IReadOnlyList<FileText> Run(
        IReadOnlyList<FileText> files,
        ICollection<InactiveCodeWarning>? warnings = null)
    {
        ArgumentNullException
            .ThrowIfNull(
                files);

        if (files.Count == 0)
        {
            return files;
        }

        var trees
            = new SyntaxTree[files.Count];

        for (
            int index = 0;
            index < files.Count;
            index++)
        {
            trees[index]
                = CSharpSyntaxTree
                    .ParseText(
                        files[index].Source);
        }

        // A file with parse errors is never rewritten (RewriteFile returns it untouched),
        // but it stays in the compilation: the plan builder reads it for the calls it could
        // make (UncompiledCode), which a reorder would otherwise leave in the old order.
        if (trees.All(SyntaxTreeErrors.HasError))
        {
            return files;
        }

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    trees);

        var inactiveCode
            = InactiveCodeVariants
                .For(
                    [
                        cSharpCompilation
                    ]);

        var variants
            = inactiveCode
                .Variants;

        List<UnboundReference> unboundReferences
            = new();

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder
                .BuildFromSingleCompilation(
                    cSharpCompilation,
                    inactiveCode,
                    unboundReferences);

        while (!wholeSetReorderPlan
            .IsEmpty)
        {
            ConcurrentDictionary<string, byte> disagreeing
                = new(
                    StringComparer.Ordinal);

            var rewritten
                = new FileText[files.Count];

            for (
                int index = 0;
                index < files.Count;
                index++)
            {
                rewritten[index]
                    = WithSource(
                        files[index],
                        ReorderEditExtractor
                            .RewriteFile(
                                files[index].Path,
                                [
                                    new RealParse(
                                        0,
                                        cSharpCompilation,
                                        trees[index])
                                ],
                                variants,
                                wholeSetReorderPlan,
                                disagreeing));
            }

            if (disagreeing.IsEmpty)
            {
                AddWarnings(
                    warnings,
                    unboundReferences,
                    inactiveCode.Uncombined,
                    wholeSetReorderPlan,
                    PathsOf(
                        files,
                        trees,
                        variants));

                return rewritten;
            }

            wholeSetReorderPlan
                = wholeSetReorderPlan
                    .Without(
                        disagreeing
                            .Keys
                            .ToHashSet(
                                StringComparer.Ordinal));
        }

        return files;
    }

    private static FileText WithSource(
        FileText original,
        string? rewrittenText)
    {
        if (rewrittenText is null
            || rewrittenText == original.Source)
        {
            return original;
        }

        return original with
        {
            Changed = true,
            Source = rewrittenText,
        };
    }

    // The path of the file each tree of the run is, a variant's trees included: the file-only
    // run parses its trees without a path.
    private static Func<SyntaxTree, string> PathsOf(
        IReadOnlyList<FileText> files,
        SyntaxTree[] trees,
        IReadOnlyList<InactiveCodeVariant> variants)
    {
        Dictionary<SyntaxTree, string> paths
            = new();

        for (
            int index = 0;
            index < files.Count;
            index++)
        {
            paths[trees[index]]
                = files[index]
                    .Path;

            foreach (var variant in variants)
            {
                paths[variant.VariantTreeOf(trees[index])]
                    = files[index]
                        .Path;
            }
        }

        return tree => paths[tree];
    }

    /// <summary>
    /// Runs the whole-set parameter reorder over a loaded <paramref name="workspaceModel"/>
    /// and returns the rewritten text of every universe file it changed (the user's
    /// formatting scope AND out-of-scope caller files). A file absent from the result
    /// was not changed. The reorder is applied per-(project, TFM) and intersected, so
    /// the output compiles under every project and every target framework. With
    /// <paramref name="analysisCache"/> (a warm session's), the per-compilation plans are
    /// taken from it where the compilation instance is unchanged and stored where not.
    /// </summary>
    /// <exception cref="ReorderConflictException">
    /// Reorder edits from two target frameworks overlapped irreconcilably — the caller
    /// disables the reorder for the whole run.
    /// </exception>
    public static IReadOnlyDictionary<string, string> Run(
        WorkspaceModel workspaceModel,
        WorkspaceAnalysisCache? analysisCache = null,
        ICollection<InactiveCodeWarning>? warnings = null)
    {
        ArgumentNullException
            .ThrowIfNull(
                workspaceModel);

        var inactiveCode
            = InactiveCodeVariants
                .For(
                    workspaceModel
                        .Compilations
                        .Select(
                            projectCompilation =>
                                projectCompilation
                                    .Compilation)
                        .ToList());

        var variants
            = inactiveCode
                .Variants;

        List<UnboundReference> unboundReferences
            = new();

        var wholeSetReorderPlan
            = WholeSetReorderPlanBuilder
                .Build(
                    workspaceModel.Compilations,
                    workspaceModel.Outcomes,
                    inactiveCode,
                    unboundReferences,
                    analysisCache
                        ?.Plans);

        if (wholeSetReorderPlan.IsEmpty)
        {
            return EmptyRewrites;
        }

        var extractTimestamp
            = WorkspacePhaseTimers.Now();

        try
        {
            while (true)
            {
                HashSet<string> disagreeing
                    = new(
                        StringComparer.Ordinal);

                var rewrites
                    = ReorderEditExtractor
                        .Extract(
                            wholeSetReorderPlan,
                            workspaceModel,
                            disagreeing,
                            variants);

                if (disagreeing.Count == 0)
                {
                    AddWarnings(
                        warnings,
                        unboundReferences,
                        inactiveCode.Uncombined,
                        wholeSetReorderPlan,
                        tree => tree.FilePath);

                    return rewrites;
                }

                // A variant bound a call of these families differently from its base
                // compilation (#308): the plan goes again without them.
                wholeSetReorderPlan
                    = wholeSetReorderPlan
                        .Without(
                            disagreeing);

                if (wholeSetReorderPlan.IsEmpty)
                {
                    return EmptyRewrites;
                }
            }
        }
        finally
        {
            WorkspacePhaseTimers
                .Add(
                    WorkspacePhase.ReorderExtract,
                    extractTimestamp);
        }
    }

    // One warning per reference in inactive code that binds to nothing even with its symbols
    // defined and whose name reaches a family the plan reorders, and one per compilation whose
    // symbols the variants switch one at a time.
    private static void AddWarnings(
        ICollection<InactiveCodeWarning>? warnings,
        IReadOnlyList<UnboundReference> unboundReferences,
        IReadOnlyList<UncombinedSymbols> uncombined,
        WholeSetReorderPlan wholeSetReorderPlan,
        Func<SyntaxTree, string> pathOf)
    {
        if (warnings is null
            || wholeSetReorderPlan
                .IsEmpty)
        {
            return;
        }

        HashSet<string> reordered
            = new(
                wholeSetReorderPlan.FamilyKeys,
                StringComparer.Ordinal);

        var found
            = unboundReferences
                .Where(
                    unboundReference =>
                        unboundReference
                            .FamilyKeys
                            .Any(
                                reordered.Contains))
                .Select(
                    unboundReference =>
                        Warning(
                            pathOf,
                            unboundReference.Tree,
                            unboundReference.Position,
                            UnboundMessage(
                                unboundReference)))
                .Concat(
                    uncombined
                        .Select(
                            symbols =>
                                Warning(
                                    pathOf,
                                    symbols.Tree,
                                    symbols.Position,
                                    $"this code can be built with {symbols.Symbols.Count} #if symbols ({string.Join(", ", symbols.Symbols)}), more than the {InactiveCodeVariants.CombinedSymbolLimit} csf builds in every combination: it switches each alone, so check the calls two of them together could send to another overload")))
                .Distinct()
                .OrderBy(
                    warning => warning.Path,
                    StringComparer.Ordinal)
                .ThenBy(warning => warning.Line);

        foreach (var warning in found)
        {
            warnings
                .Add(
                    warning);
        }
    }

    private static InactiveCodeWarning Warning(
        Func<SyntaxTree, string> pathOf,
        SyntaxTree tree,
        int position,
        string message)
        => new(
            pathOf(
                tree),
            tree
                .GetLineSpan(
                    new TextSpan(
                        position,
                        0))
                .StartLinePosition
                .Line
                + 1,
            message);

    private static string UnboundMessage(
        UnboundReference unboundReference)
        => unboundReference
            .Kind switch
        {
            UnboundReferenceKind.Call =>
                $"inactive #if code calls '{unboundReference.Name}', which binds to nothing even with its symbols defined, and csf reorders the parameters of a method or constructor of that name: check its arguments",
            UnboundReferenceKind.ReflectedType =>
                $"inactive #if code hands '{unboundReference.Name}' to typeof or to a call that binds to nothing even with its symbols defined, and csf reorders the parameters of members of '{unboundReference.Name}': check whatever reflects over them",
            UnboundReferenceKind.TargetTypedNew =>
                "inactive #if code has a target-typed new(...) that binds to nothing even with its symbols defined, and csf reorders the parameters of a constructor: check its arguments",
            _ =>
                $"#if code that no symbol set compiles may call {unboundReference.Name}, whose parameters csf reorders: csf leaves this code as written, so check it",
        };

    /// <summary>One file's source text before and after the pre-pass.</summary>
    public sealed record FileText(
        string Path,
        string Source)
    {
        /// <summary>True when the pre-pass changed this file's text.</summary>
        public bool Changed { get; init; }
    }
}
