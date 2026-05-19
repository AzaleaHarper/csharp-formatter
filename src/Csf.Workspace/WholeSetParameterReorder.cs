using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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
    /// <summary>
    /// Runs the whole-set parameter reorder over <paramref name="files"/> and returns
    /// every file's (possibly rewritten) text. Files whose text is unchanged carry
    /// <see cref="FileText.Changed"/> = <c>false</c>. A file that fails to parse is
    /// returned unchanged — the per-file pipeline reports its parse error.
    /// </summary>
    public static IReadOnlyList<FileText> Run(
        IReadOnlyList<FileText> files)
    {
        ArgumentNullException.ThrowIfNull(
            files);

        if (files.Count == 0)
        {
            return files;
        }

        var trees = new SyntaxTree[files.Count];

        for (
            int index = 0;
            index < files.Count;
            index++)
        {
            trees[index] = CSharpSyntaxTree.ParseText(
                files[index]
                    .Source);
        }

        // A file with parse errors cannot be reordered soundly — exclude its tree from
        // the compilation and return it untouched.
        var usableTrees
            = trees
                .Where(tree => !HasParseError(tree))
                .ToImmutableArray();

        if (usableTrees.Length == 0)
        {
            return files;
        }

        var cSharpCompilation = FileSetCompilation.Create(
            usableTrees);

        var planner = new ReorderPlanner(
            cSharpCompilation);

        IReadOnlyDictionary<ISymbol, int[]> plan
            = planner
                .BuildPlan()
                .Permutations;

        if (plan.Count == 0)
        {
            return files;
        }

        var rewritten = new FileText[files.Count];

        for (
            int index = 0;
            index < files.Count;
            index++)
        {
            rewritten[index] = RewriteFile(
                files[index],
                trees[index],
                cSharpCompilation,
                plan);
        }

        return rewritten;
    }

    private static bool HasParseError(
        SyntaxTree tree)
        => tree
            .GetDiagnostics()
            .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private static FileText RewriteFile(
        FileText original,
        SyntaxTree tree,
        CSharpCompilation compilation,
        IReadOnlyDictionary<ISymbol, int[]> plan)
    {
        if (HasParseError(tree))
        {
            return original;
        }

        var semanticModel
            = compilation
                .GetSemanticModel(
                    tree);

        var rewriter = new CallSiteAndDeclarationRewriter(
            semanticModel,
            plan);

        var syntaxNode = rewriter
            .Visit(
                tree
                .GetRoot())!;

        var rewrittenText
            = syntaxNode
                .ToFullString();

        if (rewrittenText == original.Source)
        {
            return original;
        }

        return original with
        {
            Changed = true,
            Source = rewrittenText,
        };
    }

    /// <summary>One file's source text before and after the pre-pass.</summary>
    public sealed record FileText(
        string Path,
        string Source)
    {
        /// <summary>True when the pre-pass changed this file's text.</summary>
        public bool Changed { get; init; }
    }
}
