using System.Collections.Generic;
using System.Linq;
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
        var rewrites = new Dictionary<string, string>(
            StringComparer.Ordinal);

        foreach (string filePath in workspaceModel.Universe)
        {
            var rewritten = RewriteFile(
                filePath,
                wholeSetReorderPlan,
                workspaceModel);

            if (rewritten is not null)
            {
                rewrites[filePath] = rewritten;
            }
        }

        return rewrites;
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
                .Compilation
                .SyntaxTrees
                .First(tree => string.Equals(tree.FilePath, filePath, StringComparison.Ordinal));

        if (HasParseError(syntaxTree))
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

    private static bool HasParseError(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetDiagnostics()
            .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
