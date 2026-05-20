using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// Applies a <see cref="WholeSetReorderPlan"/> to every file in the universe and
/// returns each changed file's rewritten text.
/// </summary>
/// <remarks>
/// A file is parsed once per target framework that compiles it. For each parse the
/// existing <see cref="CallSiteAndDeclarationRewriter"/> produces a rewritten tree;
/// the difference is captured as <see cref="TextChange"/>s and unioned across the
/// file's TFM parses. An identical edit from two parses dedupes; disjoint edits
/// (call sites active under different <c>#if</c>s) coexist; an overlapping conflict
/// throws <see cref="ReorderConflictException"/>.
/// </remarks>
internal static class ReorderEditExtractor
{
    public static IReadOnlyDictionary<string, string> Extract(
        WorkspaceModel workspaceModel,
        WholeSetReorderPlan wholeSetReorderPlan)
    {
        // Files are independent: each parses its own per-TFM trees, builds its own
        // SemanticModel, runs its own rewriter, and emits its own (path -> text)
        // entry. Roslyn's SemanticModel.Compilation.GetSemanticModel is documented
        // thread-safe; the lazy indexes on WorkspaceModel and TfmCompilation use
        // LazyInitializer for safe publication. A ReorderConflictException raised
        // inside a worker propagates out of Parallel.ForEach as an
        // AggregateException; unwrap so callers keep seeing the original exception.
        var rewrites = new ConcurrentDictionary<string, string>(
            StringComparer.Ordinal);

        try
        {
            Parallel.ForEach(
                workspaceModel
                    .Universe,
                filePath => TryAddRewrite(filePath, rewrites, wholeSetReorderPlan, workspaceModel));
        }
        catch (AggregateException aggregateException)
        when (aggregateException.InnerException is ReorderConflictException reorderConflict)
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
        var rewritten = RewriteFile(
            filePath,
            wholeSetReorderPlan,
            workspaceModel);

        if (!(rewritten is not null))
        {
            return;
        }

        rewrites[filePath] = rewritten;
    }

    private static string? RewriteFile(
        string filePath,
        WholeSetReorderPlan wholeSetReorderPlan,
        WorkspaceModel workspaceModel)
    {
        var changes = new List<TextChange>();

        SourceText? sourceText = null;

        foreach (TfmCompilation tfmCompilation in workspaceModel.TfmCompilationsContaining(filePath))
        {
            CollectChanges(
                changes,
                filePath,
                ref sourceText,
                tfmCompilation,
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

        return string.Equals(
            rewritten,
            sourceText
                .ToString(),
            StringComparison.Ordinal)
            ? null
            : rewritten;
    }

    private static void CollectChanges(
        List<TextChange> changes,
        string filePath,
        ref SourceText? originalText,
        TfmCompilation tfmCompilation,
        WholeSetReorderPlan wholeSetReorderPlan)
    {
        var syntaxTree
            = tfmCompilation
                .SyntaxTreeFor(
                    filePath);

        if (syntaxTree is null
            || SyntaxTreeErrors.HasError(syntaxTree))
        {
            // A parse-broken file cannot be rewritten soundly; the per-file
            // pipeline reports its parse error.
            return;
        }

        originalText
            ??= syntaxTree
                .GetText();

        var perTfmPlan
            = wholeSetReorderPlan
                .ForTfm(
                    tfmCompilation
                    .TargetFramework);

        if (perTfmPlan.Count == 0)
        {
            return;
        }

        var rewriter = new CallSiteAndDeclarationRewriter(
            tfmCompilation
                .Compilation
                .GetSemanticModel(
                    syntaxTree),
            perTfmPlan);

        var syntaxNode = rewriter
            .Visit(
                syntaxTree
                .GetRoot())!;

        var rewrittenTree
            = syntaxTree
                .WithRootAndOptions(
                    syntaxNode,
                    syntaxTree
                    .Options);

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
