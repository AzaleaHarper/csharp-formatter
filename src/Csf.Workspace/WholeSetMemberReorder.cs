using Csf.Layout.Rewriters;
using Csf.Layout.Rewriters.Semantic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// The member-ordering pre-pass (spec § 7) over every file of one run: the syntactic
/// kind grouping (<see cref="MemberReorderRewriter"/>), then the newspaper rule
/// (<see cref="NewspaperOrderRewriter"/>). The newspaper rule finds a method's helpers
/// by binding its calls, and a call binds as in the project only when the types its
/// arguments use resolve, which are often declared in other files of the set; one
/// compilation over all the trees lets them bind. Members are independent declarations,
/// so unlike <see cref="WholeSetParameterReorder"/> this needs no call-site rewrite and
/// no safety gate.
/// </summary>
public static class WholeSetMemberReorder
{
    /// <summary>
    /// Every file's text after the reorder. A file that fails to parse is returned unchanged
    /// for the per-file pipeline to report. <paramref name="initializerProofs"/>, from the
    /// loaded project, proves which initializers run no code where the syntax alone cannot.
    /// </summary>
    public static IReadOnlyList<FileText> Run(
        IReadOnlyList<FileText> files,
        InitializerProofs? initializerProofs = null)
    {
        ArgumentNullException
            .ThrowIfNull(
                files);

        if (files.Count == 0)
        {
            return files;
        }

        // The newspaper pass needs a semantic model of the kind-grouped tree, so every
        // tree is kind-grouped first and one compilation is built over the results:
        // replacing each tree in the compilation in turn would cost O(file count²).
        var originalTrees
            = new SyntaxTree[files.Count];

        var kindGroupedTrees
            = new SyntaxTree[files.Count];

        Parallel
            .For(
                0,
                files
                    .Count,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                },
                index =>
                    {
                        var syntaxTree
                            = CSharpSyntaxTree
                                .ParseText(
                                    files[index]
                                        .Source);

                        originalTrees[index]
                            = syntaxTree;

                        kindGroupedTrees[index]
                            = KindGroupedTreeOrOriginal(
                                syntaxTree,
                                files[index],
                                initializerProofs);
                    });

        var usableKindGroupedTrees
            = kindGroupedTrees
                .Where(
                    tree => !SyntaxTreeErrors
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

        // GetSemanticModel on one immutable compilation is thread-safe and each file has
        // its own rewriter and result slot, so the parallel loop is deterministic.
        Parallel
            .For(
                0,
                files
                    .Count,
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

    private static SyntaxTree KindGroupedTreeOrOriginal(
        SyntaxTree originalTree,
        FileText file,
        InitializerProofs? initializerProofs)
    {
        if (SyntaxTreeErrors
            .HasError(
                originalTree))
        {
            return originalTree;
        }

        var root
            = originalTree
                .GetRoot();

        var kindGrouped
            = new MemberReorderRewriter()
                .Visit(
                    root);

        if (initializerProofs is not null
            && ProvenMembers(
                file,
                initializerProofs,
                kindGrouped,
                root) is
            {
                Count: > 0
            } provenMembers)
        {
            kindGrouped
                = new MemberReorderRewriter()
                    .Visit(
                        Marked(
                            provenMembers,
                            root));
        }

        return ((CompilationUnitSyntax)kindGrouped)
            .SyntaxTree;
    }

    // The members of `root` the project proves run no code, where the syntax alone counts
    // them as code. Binding is sought only where it can change the order: among the
    // members whose initializers a proof could accept, and only when taking all of them
    // as proven would group the file differently from `kindGrouped`.
    private static List<MemberDeclarationSyntax> ProvenMembers(
        FileText file,
        InitializerProofs initializerProofs,
        SyntaxNode kindGrouped,
        SyntaxNode root)
    {
        var candidates
            = root
                .DescendantNodes(
                    node => node is not MemberDeclarationSyntax
                        or BaseNamespaceDeclarationSyntax
                        or TypeDeclarationSyntax)
                .OfType<MemberDeclarationSyntax>()
                .Where(
                    member => member is BaseFieldDeclarationSyntax
                        or PropertyDeclarationSyntax
                        && MemberReorderRewriter
                            .MayRunCodeBySyntax(
                                member)
                        && InitializerProof
                            .MayBeProvable(
                                member))
                .ToList();

        if (candidates.Count == 0
            || string
                .Equals(
                    new MemberReorderRewriter()
                        .Visit(
                            Marked(
                                candidates,
                                root))
                        .ToFullString(),
                    kindGrouped
                        .ToFullString(),
                    StringComparison.Ordinal))
        {
            return [];
        }

        if (initializerProofs
                .For(
                    file
                        .Path,
                    file
                        .Source) is not { } fileProof)
        {
            return [];
        }

        return candidates
            .Where(
                fileProof
                    .RunsNoCode)
            .ToList();
    }

    private static SyntaxNode Marked(
        IEnumerable<MemberDeclarationSyntax> members,
        SyntaxNode root)
        => root
            .ReplaceNodes(
                members,
                (_, member) => member
                    .WithAdditionalAnnotations(
                        MemberReorderRewriter.ProvenToRunNoCode));

    private static FileText NewspaperRewriteFile(
        CSharpCompilation compilation,
        SyntaxTree kindGroupedTree,
        FileText original,
        SyntaxTree originalTree)
    {
        if (SyntaxTreeErrors
            .HasError(
                originalTree))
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
                    kindGroupedTree
                        .GetRoot());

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

    public sealed record FileText(
        string Path,
        string Source)
    {
        public bool Changed { get; init; }
    }
}
