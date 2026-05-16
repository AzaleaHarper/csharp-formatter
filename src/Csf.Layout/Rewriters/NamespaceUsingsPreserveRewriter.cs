using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Hoists <c>using</c> directives declared INSIDE a block-scoped namespace body
/// (<c>namespace X { using Y; ... }</c>) up onto the compilation unit, where spec
/// § 4.6 says usings belong. Runs before <see cref="FileScopedNamespaceRewriter"/>:
/// without this pass the file-scoped conversion keeps the usings on a node the
/// renderer never emits, so they are silently dropped and the round-trip check
/// fails. <see cref="AlphabetizeUsingsRewriter"/> later sorts the merged list.
/// Only the SOLE-top-level-namespace shape is hoisted — multi-namespace files keep
/// per-namespace usings (each namespace stays block-scoped).
/// </summary>
public sealed class NamespaceUsingsPreserveRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitCompilationUnit(CompilationUnitSyntax node)
    {
        if (!IsSoleNamespace(node, out NamespaceDeclarationSyntax? namespaceDecl))
        {
            return base.VisitCompilationUnit(node);
        }
        if (namespaceDecl!.Usings.Count == 0)
        {
            return base.VisitCompilationUnit(node);
        }

        NamespaceDeclarationSyntax strippedNamespace = namespaceDecl
            .WithUsings(default);
        return node
            .WithUsings(node.Usings.AddRange(NormalizeLeadingTrivia(namespaceDecl.Usings)))
            .WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(strippedNamespace));
    }

    private static bool IsSoleNamespace(
        CompilationUnitSyntax compilationUnit,
        out NamespaceDeclarationSyntax? sole)
    {
        sole = null;
        if (compilationUnit.Members.Count != 1) return false;
        if (compilationUnit.Members[0] is not NamespaceDeclarationSyntax namespaceDecl) return false;
        sole = namespaceDecl;
        return true;
    }

    // A hoisted using carried the namespace body's +1 indentation as leading
    // trivia; the renderer re-derives all whitespace, so strip it to a single
    // leading newline so the raw tree reads cleanly before layout runs.
    private static IEnumerable<UsingDirectiveSyntax> NormalizeLeadingTrivia(
        SyntaxList<UsingDirectiveSyntax> usings)
        => usings.Select(u => u
            .WithLeadingTrivia(SyntaxFactory.LineFeed)
            .WithTrailingTrivia(SyntaxFactory.LineFeed));
}
