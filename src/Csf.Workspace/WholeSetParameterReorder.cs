using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// The parameter-reorder pre-pass (spec § 12, parameter reorder). A signature reordered in
/// one file alone leaves its callers in other files stale, so the pass runs over every
/// file of one run, before the per-file pipeline, and rewrites every call to match. A
/// signature is reordered only when every reference to it can be rewritten; one that
/// cannot (a method group, <c>nameof</c>, dynamic dispatch, a symbol that does not bind)
/// keeps its whole family as written, since the formatted set must compile. The order
/// itself comes from <c>Csf.Layout.Rewriters.Semantic.ParameterReorder</c>.
/// </summary>
public static class WholeSetParameterReorder
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRewrites
        = new Dictionary<string, string>();

    /// <summary>
    /// Every file's text after the reorder of the files alone, bound against the BCL. A file
    /// that fails to parse is returned unchanged for the per-file pipeline to report.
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
                        files[index]
                            .Source);
        }

        // A file with parse errors is never rewritten (RewriteFile returns it untouched),
        // but it stays in the compilation: the plan builder reads it for the calls it could
        // make (UncompiledCode), which a reorder would otherwise leave in the old order.
        if (trees
            .All(
                SyntaxTreeErrors.HasError))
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
                                files[index]
                                    .Path,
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

            if (disagreeing
                .IsEmpty)
            {
                AddWarnings(
                    warnings,
                    unboundReferences,
                    inactiveCode
                        .Uncombined,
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
    /// The rewritten text of every universe file the reorder changed, out-of-scope callers
    /// included. The plan is made per (project, TFM) and intersected, so the output compiles
    /// under every project and target framework. A warm session's
    /// <paramref name="analysisCache"/> supplies the plan of every compilation instance it
    /// has seen.
    /// </summary>
    /// <exception cref="ReorderConflictException">
    /// Two target frameworks' edits could not be reconciled; the caller disables the reorder
    /// for the whole run.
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
                            projectCompilation => projectCompilation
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
                    workspaceModel
                        .Compilations,
                    workspaceModel
                        .Outcomes,
                    inactiveCode,
                    unboundReferences,
                    analysisCache
                        ?.Plans);

        if (wholeSetReorderPlan
            .IsEmpty)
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
                        inactiveCode
                            .Uncombined,
                        wholeSetReorderPlan,
                        tree => tree
                            .FilePath);

                    return rewrites;
                }

                // A variant bound a call of these families differently from its base
                // compilation (#308): the plan goes again without them.
                wholeSetReorderPlan
                    = wholeSetReorderPlan
                        .Without(
                            disagreeing);

                if (wholeSetReorderPlan
                    .IsEmpty)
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
                wholeSetReorderPlan
                    .FamilyKeys,
                StringComparer.Ordinal);

        var found
            = unboundReferences
                .Where(
                    unboundReference => unboundReference
                        .FamilyKeys
                        .Any(
                            reordered
                                .Contains))
                .Select(
                    unboundReference => Warning(
                        pathOf,
                        unboundReference
                            .Tree,
                        unboundReference
                            .Position,
                        UnboundMessage(
                            unboundReference)))
                .Concat(
                    uncombined
                        .Select(
                            symbols => Warning(
                                pathOf,
                                symbols
                                    .Tree,
                                symbols
                                    .Position,
                                $"this code can be built with {symbols.Symbols.Count} #if symbols ({string.Join(", ", symbols.Symbols)}), more than the {InactiveCodeVariants.CombinedSymbolLimit} csf builds in every combination: it switches each alone, so check the calls two of them together could send to another overload")))
                .Distinct()
                .OrderBy(
                    warning => warning
                        .Path,
                    StringComparer.Ordinal)
                .ThenBy(
                    warning => warning
                        .Line);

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
            UnboundReferenceKind.Call => $"inactive #if code calls '{unboundReference.Name}', which binds to nothing even with its symbols defined, and csf reorders the parameters of a method or constructor of that name: check its arguments",
            UnboundReferenceKind.ReflectedType => $"inactive #if code hands '{unboundReference.Name}' to typeof or to a call that binds to nothing even with its symbols defined, and csf reorders the parameters of members of '{unboundReference.Name}': check whatever reflects over them",
            UnboundReferenceKind.TargetTypedNew => "inactive #if code has a target-typed new(...) that binds to nothing even with its symbols defined, and csf reorders the parameters of a constructor: check its arguments",
            _ => $"#if code that no symbol set compiles may call {unboundReference.Name}, whose parameters csf reorders: csf leaves this code as written, so check it",
        };

    public sealed record FileText(
        string Path,
        string Source)
    {
        public bool Changed { get; init; }
    }
}
