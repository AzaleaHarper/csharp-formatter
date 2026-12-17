using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// A file's tree as a compilation reads it: at the compilation's own C# version.
/// </summary>
/// <remarks>
/// <para>
/// Roslyn reads all the trees of one compilation at one language version, and refuses a tree
/// parsed at another (<c>ArgumentException: Inconsistent language versions</c>). csf builds a
/// compilation per target framework, at the version that framework compiles at, so a project that
/// targets net9.0 and net11.0 has a C# 13 and a C# 15 compilation, while csf parses the file it
/// formats once, at its newest framework's version. Before another framework's compilation binds
/// the file, the file's text is parsed again at that compilation's version.
/// </para>
/// <para>
/// Parsed again, not relabelled: the version decides what some text is. From C# 14, <c>field</c>
/// in an accessor parses as the property's backing field, and a tree keeps the reading it was
/// parsed with at whatever version it is bound, so a C# 15 tree bound at C# 13 still reads the
/// backing field where the C# 13 build reads the class's member named <c>field</c>.
/// </para>
/// <para>
/// A rule that asks about a node asks about its counterpart in that parse, the node with the same
/// span and kind (<see cref="NodeIn{TNode}"/>). Where the two versions read the text differently
/// there may be none, and the rule proves nothing under that framework. The parse is made once per
/// tree and version.
/// </para>
/// </remarks>
public static class CompilationVersion
{
    private static readonly ConditionalWeakTable<
        SyntaxTree,
        ConcurrentDictionary<LanguageVersion, SyntaxTree>>
            Reparses
                = new();

    /// <summary>
    /// The model for <paramref name="tree"/> in <paramref name="compilation"/>, in place of
    /// <paramref name="replacedTree"/>, the compilation's tree for the same file. The model's tree is
    /// <see cref="TreeFor"/>'s: <paramref name="tree"/>, or its text parsed at the compilation's
    /// version.
    /// </summary>
    public static SemanticModel ModelFor(
        Compilation compilation,
        SyntaxTree replacedTree,
        SyntaxTree tree)
    {
        var syntaxTree
            = TreeFor(
                compilation,
                tree);

        return (ReferenceEquals(
            replacedTree,
            syntaxTree)
            ? compilation
            : compilation
                .ReplaceSyntaxTree(
                    replacedTree,
                    syntaxTree))
            .GetSemanticModel(
                syntaxTree);
    }

    /// <summary>
    /// <paramref name="node"/>'s counterpart in <paramref name="tree"/>, a parse of the text of
    /// <paramref name="node"/>'s tree: the node itself when it is in that tree, else the node there
    /// with the same span and kind, or null when that parse reads the text there differently.
    /// </summary>
    public static TNode? NodeIn<TNode>(
        TNode node,
        SyntaxTree tree)
        where TNode : SyntaxNode
    {
        if (ReferenceEquals(
            node
                .SyntaxTree,
            tree))
        {
            return node;
        }

        var root
            = tree
                .GetRoot();

        if (!root
            .FullSpan
            .Contains(
                node
                    .Span))
        {
            return null;
        }

        // From the innermost node around the span outwards: a node and its parent can share a
        // span (an argument and its expression), so the kind decides; past the span, no node can.
        for (
            var candidate
                = root
                    .FindNode(
                        node
                            .Span,
                        findInsideTrivia: true,
                        getInnermostNodeForTie: true);
            candidate is not null
                && candidate.Span.Length <= node.Span.Length;
            candidate = candidate.Parent)
        {
            if (candidate.Span == node.Span
                && candidate.RawKind == node.RawKind)
            {
                return candidate as TNode;
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="tree"/> when <paramref name="compilation"/> reads at the tree's version,
    /// else the tree's text parsed at the compilation's version, with the tree's other parse
    /// options and its path.
    /// </summary>
    public static SyntaxTree TreeFor(
        Compilation compilation,
        SyntaxTree tree)
    {
        var languageVersion
            = ((CSharpCompilation)compilation)
                .LanguageVersion;

        if (((CSharpParseOptions)tree
            .Options)
            .LanguageVersion
            == languageVersion)
        {
            return tree;
        }

        return Reparses
            .GetValue(
                tree,
                static _ => new())
            .GetOrAdd(
                languageVersion,
                static (version, source) => CSharpSyntaxTree
                    .ParseText(
                        source
                            .GetText(),
                        ((CSharpParseOptions)source
                            .Options)
                            .WithLanguageVersion(
                                version),
                        source
                            .FilePath),
                tree);
    }
}
