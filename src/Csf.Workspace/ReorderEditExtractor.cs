using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Applies a <see cref="WholeSetReorderPlan"/> to every file in the universe and
/// returns each changed file's rewritten text.
/// </summary>
/// <remarks>
/// <para>
/// A file is parsed once per <see cref="ProjectCompilation"/> that compiles it
/// (one entry per (project, TFM) the file participates in). For each parse the
/// <see cref="CallSiteAndDeclarationRewriter"/> records every list it reorders
/// (<see cref="ReorderEdit"/>), and the file's new text is composed of the lists of
/// all its parses (<see cref="ReorderEdits"/>): a list two parses reorder is written
/// once, and a list one parse compiles is placed inside the list that holds it.
/// Edits that cannot be composed throw <see cref="ReorderConflictException"/>.
/// </para>
/// <para>
/// The variants (#308) parse it too, so the code only they compile is rewritten. Every two
/// parses must make the same edits in the code both compile, list by list
/// (<see cref="ReorderEdit"/>): when an overload or a <c>using</c> that only one of them
/// compiles takes a call over, the other's edit would leave the file wrong under one of them,
/// so the family of every list they reorder apart is reported, and the caller applies the plan
/// again without them.
/// </para>
/// </remarks>
internal static class ReorderEditExtractor
{
    public static IReadOnlyDictionary<string, string> Extract(
        WholeSetReorderPlan wholeSetReorderPlan,
        WorkspaceModel workspaceModel,
        ISet<string>? disagreeingFamilies = null,
        IReadOnlyList<InactiveCodeVariant>? variants = null)
    {
        // Files are independent: each parses its own per-(project, TFM) trees,
        // builds its own SemanticModel, runs its own rewriter, and emits its own
        // (path -> text) entry. Roslyn's SemanticModel.Compilation.GetSemanticModel
        // is documented thread-safe; the lazy indexes on WorkspaceModel and
        // ProjectCompilation use LazyInitializer for safe publication. A
        // ReorderConflictException raised inside a worker propagates out of
        // Parallel.ForEach as an AggregateException; unwrap so callers keep
        // seeing the original exception.
        ConcurrentDictionary<string, string> rewrites
            = new(
                StringComparer.Ordinal);

        ConcurrentDictionary<string, byte> disagreeing
            = new(
                StringComparer.Ordinal);

        Dictionary<ProjectCompilation, int> indexOf
            = new(
                ReferenceEqualityComparer.Instance);

        for (
            var index = 0;
            index < workspaceModel.Compilations.Count;
            index++)
        {
            indexOf[workspaceModel.Compilations[index]]
                = index;
        }

        try
        {
            Parallel
                .ForEach(
                    workspaceModel.Universe,
                    filePath =>
                        TryAddRewrite(
                            filePath,
                            rewrites,
                            RewriteFile(
                                filePath,
                                RealParsesOf(
                                    filePath,
                                    indexOf,
                                    workspaceModel),
                                variants ?? [],
                                wholeSetReorderPlan,
                                disagreeing)));
        }
        catch (AggregateException aggregateException)
        when (aggregateException
                .InnerException is ReorderConflictException reorderConflict)
        {
            throw reorderConflict;
        }

        disagreeingFamilies
            ?.UnionWith(
                disagreeing.Keys);

        return rewrites;
    }

    private static void TryAddRewrite(
        string filePath,
        ConcurrentDictionary<string, string> rewrites,
        string? rewritten)
    {
        if (rewritten is null)
        {
            return;
        }

        rewrites[filePath]
            = rewritten;
    }

    private static List<RealParse> RealParsesOf(
        string filePath,
        Dictionary<ProjectCompilation, int> indexOf,
        WorkspaceModel workspaceModel)
    {
        List<RealParse> parses
            = new();

        foreach (ProjectCompilation projectCompilation in workspaceModel
                .ProjectCompilationsContaining(
                    filePath))
        {
            if (projectCompilation
                    .SyntaxTreeFor(
                        filePath) is { } syntaxTree)
            {
                parses
                    .Add(
                        new RealParse(
                            indexOf[projectCompilation],
                            projectCompilation.Compilation,
                            syntaxTree));
            }
        }

        return parses;
    }

    /// <summary>
    /// The rewritten text of one file from its tree in each real compilation that compiles it
    /// and in each variant read from one of them, or null when nothing changes. Every two of
    /// those trees must make the same edits in the code both compile: the families of the
    /// edits they disagree on go to <paramref name="disagreeing"/>.
    /// </summary>
    public static string? RewriteFile(
        string filePath,
        IReadOnlyList<RealParse> realParses,
        IReadOnlyList<InactiveCodeVariant> variants,
        WholeSetReorderPlan wholeSetReorderPlan,
        ConcurrentDictionary<string, byte> disagreeing)
    {
        // A parse-broken tree cannot be rewritten soundly; the per-file pipeline reports its
        // parse error.
        var parses
            = Parses(
                realParses,
                variants)
                .Where(
                    parse =>
                        !SyntaxTreeErrors
                            .HasError(
                                parse.Tree))
                .ToList();

        if (parses.Count == 0
            || wholeSetReorderPlan
                .IsEmpty)
        {
            return null;
        }

        var rewrites
            = parses
                .Select(
                    parse =>
                        Rewrite(
                            parse.Compilation,
                            filePath,
                            parse.Tree,
                            wholeSetReorderPlan))
                .ToList();

        if (!Agree(
            disagreeing,
            rewrites))
        {
            // The plan is applied again without the families recorded.
            return null;
        }

        var sourceText
            = parses[0]
                .Tree
                .GetText();

        var changes
            = ReorderEdits
                .Compose(
                    filePath,
                    sourceText,
                    rewrites
                        .Select(rewrite => rewrite.Edits));

        if (changes.Count == 0)
        {
            return null;
        }

        var rewritten
            = sourceText
                .WithChanges(
                    changes)
                .ToString();

        return string
            .Equals(
                rewritten,
                sourceText.ToString(),
                StringComparison.Ordinal)
            ? null
            : rewritten;
    }

    // The file's tree in each real compilation, then in each variant read from one of them.
    private static IEnumerable<(CSharpCompilation Compilation, SyntaxTree Tree)> Parses(
        IReadOnlyList<RealParse> realParses,
        IReadOnlyList<InactiveCodeVariant> variants)
    {
        foreach (var realParse in realParses)
        {
            yield return (realParse.Compilation, realParse.Tree);
        }

        foreach (var variant in variants)
        {
            foreach (var realParse in realParses)
            {
                if (realParse.Index == variant.Base)
                {
                    yield return (
                        variant
                            .Compilation,
                        variant
                            .VariantTreeOf(
                                realParse.Tree));
                }
            }
        }
    }

    // The plan's edits in one parse of a file. The file's text made of them alone must be the
    // rewriter's: the rewriter changes nothing but the lists it records, and the lists inside a
    // list land where its element moved. A file is never written from a record that is not whole.
    private static Rewrite Rewrite(
        CSharpCompilation compilation,
        string filePath,
        SyntaxTree syntaxTree,
        WholeSetReorderPlan wholeSetReorderPlan)
    {
        CallSiteAndDeclarationRewriter callSiteAndDeclarationRewriter
            = new(
                compilation
                    .GetSemanticModel(
                        syntaxTree),
                wholeSetReorderPlan);

        var root
            = syntaxTree
                .GetRoot();

        var rewrittenRoot
            = callSiteAndDeclarationRewriter
                .Visit(
                    root);

        var edits
            = callSiteAndDeclarationRewriter
                .Edits;

        var sourceText
            = syntaxTree
                .GetText();

        var whole
            = ReferenceEquals(
                rewrittenRoot,
                root)
                ? edits.Count == 0
                : string
                    .Equals(
                        sourceText
                            .WithChanges(
                                ReorderEdits
                                    .Compose(
                                        filePath,
                                        sourceText,
                                        [
                                            edits
                                        ]))
                            .ToString(),
                        rewrittenRoot.ToFullString(),
                        StringComparison.Ordinal);

        if (!whole)
        {
            throw new ReorderConflictException(
                $"the reorder of {filePath} changed code outside the lists it records");
        }

        return new Rewrite(
            edits,
            UncompiledCode
                .InactiveSpans(
                    syntaxTree));
    }

    // True when every two rewrites reorder alike every list in the code both compile.
    // Otherwise records the family of each list one of them reorders and the other does not,
    // or reorders otherwise.
    private static bool Agree(
        ConcurrentDictionary<string, byte> disagreeing,
        List<Rewrite> rewrites)
    {
        var agree
            = true;

        for (
            var first = 0;
            first < rewrites.Count;
            first++)
        {
            for (
                var second
                    = first + 1;
                second < rewrites.Count;
                second++)
            {
                foreach (var familyKey in FamiliesReorderedApart(
                        rewrites[first],
                        rewrites[second]))
                {
                    disagreeing
                        .TryAdd(
                            familyKey,
                            0);

                    agree
                        = false;
                }
            }
        }

        return agree;
    }

    private static IEnumerable<string> FamiliesReorderedApart(
        Rewrite first,
        Rewrite second)
    {
        var fromFirst
            = EditsBySpan(
                first,
                second.Inactive);

        var fromSecond
            = EditsBySpan(
                second,
                first.Inactive);

        return NotMadeAlike(
            fromFirst,
            fromSecond)
            .Concat(
                NotMadeAlike(
                    fromSecond,
                    fromFirst));
    }

    // A rewrite's edits in the code the other parse compiles too, by the list they reorder.
    private static Dictionary<TextSpan, ReorderEdit> EditsBySpan(
        Rewrite rewrite,
        IReadOnlyList<TextSpan> otherInactive)
    {
        Dictionary<TextSpan, ReorderEdit> editsBySpan
            = new();

        foreach (var edit in rewrite
                .Edits)
        {
            if (!IsWithin(
                edit.Span,
                otherInactive))
            {
                editsBySpan
                    .TryAdd(
                        edit.Span,
                        edit);
            }
        }

        return editsBySpan;
    }

    private static bool IsWithin(
        TextSpan span,
        IReadOnlyList<TextSpan> spans)
        => spans
            .Any(outer => outer.Contains(span));

    // The family of each edit of one parse that the other does not make alike.
    private static IEnumerable<string> NotMadeAlike(
        Dictionary<TextSpan, ReorderEdit> edits,
        Dictionary<TextSpan, ReorderEdit> otherEdits)
        => edits
            .Values
            .Where(
                edit =>
                    !otherEdits
                        .TryGetValue(
                            edit.Span,
                            out var other)
                    || !string
                        .Equals(
                            other.Text,
                            edit.Text,
                            StringComparison.Ordinal))
            .Select(edit => edit.FamilyKey);
}

/// <summary>A file's tree in one real compilation, and that compilation's index in the set.</summary>
internal readonly record struct RealParse(
    int Index,
    CSharpCompilation Compilation,
    SyntaxTree Tree);

/// <summary>The lists a plan reorders in one tree of a file, and the code that tree leaves off.</summary>
internal sealed record Rewrite(
    IReadOnlyList<ReorderEdit> Edits,
    List<TextSpan> Inactive);
