using Csf.Layout.Rewriters;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// Whole-file-set member-reorder pre-pass. It applies the spec § 4.7 "newspaper"
/// member ordering to every type body in every file of one format invocation:
/// the syntactic kind grouping (<see cref="MemberReorderRewriter"/>) followed by
/// the semantic newspaper rule (<see cref="NewspaperOrderRewriter"/>).
/// </summary>
/// <remarks>
/// <para>
/// WHY WHOLE-SET. The newspaper rule's family handling — "reorder a signature
/// family only when we own its whole source" — needs to see the entire file set:
/// an interface and its implementer, or a base method and its overrides, often
/// live in different files. Building one <see cref="CSharpCompilation"/> over all
/// the trees (<see cref="FileSetCompilation"/>) lets <see cref="NewspaperOrderRewriter"/>
/// resolve a family root that lives in a sibling file as in-source, so the family
/// is reordered; a family root in metadata stays external and its members are
/// pinned. It runs once per invocation, before the per-file pipeline.
/// </para>
/// <para>
/// SAFETY. Member reordering does not touch call sites — members are independent
/// declarations — so unlike <see cref="WholeSetParameterReorder"/> it needs no
/// call-site rewrite and no safety gate. The two correctness invariants are
/// honoured inside <see cref="NewspaperOrderRewriter"/> /
/// <see cref="MemberReorderRewriter"/>: a type whose field/property initializer
/// references a sibling is left untouched (initializer-evaluation order is
/// significant), and enum members are never reordered (positional contract).
/// </para>
/// </remarks>
public static class WholeSetMemberReorder
{
    /// <summary>
    /// Runs the whole-set member reorder over <paramref name="files"/> and returns
    /// every file's (possibly rewritten) text. A file that fails to parse is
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

        // A file with parse errors cannot be reordered soundly — exclude its tree
        // from the compilation so the family resolution is not skewed by it.
        SyntaxTree[] usableTrees
            = trees
                .Where(tree => !HasParseError(tree))
                .ToArray();

        if (usableTrees.Length == 0)
        {
            return files;
        }

        var cSharpCompilation = FileSetCompilation.Create(
            usableTrees);

        var rewritten = new FileText[files.Count];

        for (
            int index = 0;
            index < files.Count;
            index++)
        {
            rewritten[index] = RewriteFile(
                files[index],
                trees[index],
                cSharpCompilation);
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
        CSharpCompilation compilation)
    {
        if (HasParseError(tree))
        {
            return original;
        }

        // The syntactic kind-grouping pass first; it produces a fresh tree, so a
        // model bound to the original would go stale — rebind before the
        // semantic newspaper pass (which resolves family roots whole-set).
        var compilationUnitSyntax = (CompilationUnitSyntax)new MemberReorderRewriter()
            .Visit(
                tree
                .GetRoot())!;

        var syntaxTree
            = compilationUnitSyntax
                .SyntaxTree;

        var cSharpCompilation
            = compilation
                .ReplaceSyntaxTree(
                    tree,
                    syntaxTree);

        var semanticModel
            = cSharpCompilation
                .GetSemanticModel(
                    syntaxTree);

        var syntaxNode = new NewspaperOrderRewriter(
            semanticModel)
            .Visit(
                compilationUnitSyntax)!;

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
