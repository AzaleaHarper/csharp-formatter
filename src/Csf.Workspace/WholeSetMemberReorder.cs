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
        ArgumentNullException
            .ThrowIfNull(
                files);

        if (files.Count == 0)
        {
            return files;
        }

        // The member reorder is two passes: a SYNTACTIC kind-grouping
        // (MemberReorderRewriter) then a SEMANTIC newspaper pass
        // (NewspaperOrderRewriter, which resolves family roots whole-set and
        // so needs a SemanticModel bound to the post-kind-grouping tree).
        //
        // The naive shape rebuilds the compilation per file via
        // ReplaceSyntaxTree — O(file count) each, O(file count²) overall, the
        // dominant cold-start cost on a 6867-file set. Instead: run the
        // syntactic pass over every tree FIRST, build ONE compilation from the
        // already-kind-grouped trees, then bind each tree directly
        // (GetSemanticModel, no ReplaceSyntaxTree) for the semantic pass.
        var originalTrees
            = new SyntaxTree[files.Count];

        var kindGroupedTrees
            = new SyntaxTree[files.Count];

        // Each file's parse + kind-grouping is independent (fresh rewriter per file,
        // results into per-index slots), so run them in parallel — this loop and the
        // newspaper loop below were the pre-pass's largest single-threaded stretch.
        Parallel
            .For(
                0,
                files.Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                },
                index =>
                    {
                        var syntaxTree
                            = CSharpSyntaxTree
                                .ParseText(
                                    files[index].Source);

                        originalTrees[index]
                            = syntaxTree;

                        kindGroupedTrees[index]
                            = KindGroupedTreeOrOriginal(
                                syntaxTree);
                    });

        var usableKindGroupedTrees
            = kindGroupedTrees
                .Where(
                    tree =>
                        !SyntaxTreeErrors
                            .HasError(
                                tree))
                .ToArray();

        if (usableKindGroupedTrees.Length == 0)
        {
            return files;
        }

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    usableKindGroupedTrees);

        var rewritten
            = new FileText[files.Count];

        // Per-file newspaper rewrites share one immutable compilation;
        // CSharpCompilation.GetSemanticModel is documented thread-safe and each file
        // gets its own rewriter instance and result slot, so the parallel loop is
        // deterministic and byte-identical to the sequential one.
        Parallel
            .For(
                0,
                files.Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                },
                index =>
                    {
                        rewritten[index]
                            = NewspaperRewriteFile(
                                cSharpCompilation,
                                kindGroupedTrees[index],
                                files[index],
                                originalTrees[index]);
                    });

        return rewritten;
    }

    // The syntactic kind-grouping pass produces a fresh tree; a file that
    // fails to parse is left at its original tree (the per-file pipeline
    // reports the parse error and the file is excluded from the compilation).
    private static SyntaxTree KindGroupedTreeOrOriginal(
        SyntaxTree originalTree)
    {
        if (SyntaxTreeErrors.HasError(originalTree))
        {
            return originalTree;
        }

        var compilationUnitSyntax
            = (CompilationUnitSyntax)new MemberReorderRewriter()
                .Visit(
                    originalTree.GetRoot());

        return compilationUnitSyntax
            .SyntaxTree;
    }

    private static FileText NewspaperRewriteFile(
        CSharpCompilation compilation,
        SyntaxTree kindGroupedTree,
        FileText original,
        SyntaxTree originalTree)
    {
        if (SyntaxTreeErrors.HasError(originalTree))
        {
            return original;
        }

        var semanticModel
            = compilation
                .GetSemanticModel(
                    kindGroupedTree);

        var syntaxNode
            = new NewspaperOrderRewriter(
                semanticModel)
                .Visit(
                    kindGroupedTree.GetRoot());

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
