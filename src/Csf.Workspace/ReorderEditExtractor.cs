using System.Collections.Concurrent;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Applies a <see cref="WholeSetReorderPlan"/> to every file in the universe and
/// returns each changed file's rewritten text.
/// </summary>
/// <remarks>
/// A file is parsed once per <see cref="ProjectCompilation"/> that compiles it
/// (one entry per (project, TFM) the file participates in). For each parse the
/// <see cref="CallSiteAndDeclarationRewriter"/> produces a rewritten tree; the
/// difference is captured as <see cref="TextChange"/>s and unioned across the
/// file's project-compilations. An identical edit from two parses dedupes;
/// disjoint edits (call sites active under different <c>#if</c>s, or in
/// different projects' compilations of the same linked file) coexist; an
/// overlapping conflict throws <see cref="ReorderConflictException"/>.
/// </remarks>
internal static class ReorderEditExtractor
{
    public static IReadOnlyDictionary<string, string> Extract(
        WholeSetReorderPlan wholeSetReorderPlan,
        WorkspaceModel workspaceModel)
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

        try
        {
            Parallel
                .ForEach(
                    workspaceModel.Universe,
                    filePath =>
                        TryAddRewrite(
                            filePath,
                            rewrites,
                            wholeSetReorderPlan,
                            workspaceModel));
        }
        catch (AggregateException aggregateException)
        when (aggregateException
                .InnerException is ReorderConflictException reorderConflict)
        {
            throw reorderConflict;
        }

        return rewrites;
    }

    private static void TryAddRewrite(
        string filePath,
        ConcurrentDictionary<string, string> rewrites,
        WholeSetReorderPlan wholeSetReorderPlan,
        WorkspaceModel workspaceModel)
    {
        var rewritten
            = RewriteFile(
                filePath,
                wholeSetReorderPlan,
                workspaceModel);

        if (!(rewritten is not null))
        {
            return;
        }

        rewrites[filePath]
            = rewritten;
    }

    private static string? RewriteFile(
        string filePath,
        WholeSetReorderPlan wholeSetReorderPlan,
        WorkspaceModel workspaceModel)
    {
        List<TextChange> changes
            = new();

        SourceText? sourceText
            = null;

        foreach (ProjectCompilation projectCompilation in workspaceModel
                .ProjectCompilationsContaining(
                    filePath))
        {
            CollectChanges(
                changes,
                filePath,
                ref sourceText,
                projectCompilation,
                wholeSetReorderPlan);
        }

        if (changes.Count == 0
            || sourceText is null)
        {
            return null;
        }

        var rewritten
            = sourceText
                .WithChanges(
                    MergeChanges(
                        changes))
                .ToString();

        return string
            .Equals(
                rewritten,
                sourceText.ToString(),
                StringComparison.Ordinal)
            ? null
            : rewritten;
    }

    private static void CollectChanges(
        List<TextChange> changes,
        string filePath,
        ref SourceText? originalText,
        ProjectCompilation projectCompilation,
        WholeSetReorderPlan wholeSetReorderPlan)
    {
        var syntaxTree
            = projectCompilation
                .SyntaxTreeFor(
                    filePath);

        if (syntaxTree is null
            || SyntaxTreeErrors
                .HasError(
                    syntaxTree))
        {
            // A parse-broken file cannot be rewritten soundly; the per-file
            // pipeline reports its parse error.
            return;
        }

        originalText
            ??= syntaxTree
                .GetText();

        if (wholeSetReorderPlan.IsEmpty)
        {
            return;
        }

        CallSiteAndDeclarationRewriter callSiteAndDeclarationRewriter
            = new(
                projectCompilation
                    .Compilation
                    .GetSemanticModel(
                        syntaxTree),
                wholeSetReorderPlan);

        var syntaxNode
            = callSiteAndDeclarationRewriter
                .Visit(
                    syntaxTree.GetRoot());

        var rewrittenTree
            = syntaxTree
                .WithRootAndOptions(
                    syntaxNode,
                    syntaxTree.Options);

        changes
            .AddRange(
                rewrittenTree
                    .GetChanges(
                        syntaxTree));
    }

    // Sorts the unioned edits, deduplicates identical ones, and rejects an
    // overlapping conflict. The result satisfies SourceText.WithChanges's
    // non-overlapping precondition.
    private static List<TextChange> MergeChanges(
        List<TextChange> changes)
    {
        var sorted
            = changes
                .Distinct()
                .OrderBy(
                    change =>
                        change
                            .Span
                            .Start)
                .ThenBy(
                    change =>
                        change
                            .Span
                            .End)
                .ToList();

        for (
            int index = 1;
            index < sorted.Count;
            index++)
        {
            if (sorted[index].Span.OverlapsWith(sorted[index - 1].Span))
            {
                throw new ReorderConflictException(
                    $"reorder edits from different target frameworks overlap at {sorted[index]
                        .Span}");
            }
        }

        return sorted;
    }
}
