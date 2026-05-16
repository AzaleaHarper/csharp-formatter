using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Rewrites <c>namespace X { ... }</c> to <c>namespace X;</c> when the file has
/// exactly one top-level namespace declaration and that namespace does not itself
/// nest another namespace. Multi-namespace files, files where the namespace
/// coexists with sibling top-level type declarations, and files with a nested
/// namespace are left alone — the grammar disallows file-scoped form in those
/// shapes (a file-scoped namespace cannot coexist with any block namespace).
/// </summary>
public sealed class FileScopedNamespaceRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitCompilationUnit(CompilationUnitSyntax node)
    {
        if (!IsSoleTopLevelNamespace(node, out NamespaceDeclarationSyntax? namespaceDecl))
        {
            return base.VisitCompilationUnit(node);
        }

        return node.WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(
            BuildFileScoped(namespaceDecl!)));
    }

    // The minimal SyntaxFactory.FileScopedNamespaceDeclaration overload emits a
    // bare `namespace` keyword (no trailing space) and keeps the name's original
    // trailing newline before the `;`. Set the keyword/name/semicolon trivia
    // explicitly so the raw tree reads `namespace X;` before the renderer runs.
    private static FileScopedNamespaceDeclarationSyntax BuildFileScoped(
        NamespaceDeclarationSyntax source)
        => SyntaxFactory.FileScopedNamespaceDeclaration(source.Name.WithoutTrailingTrivia())
            .WithNamespaceKeyword(
                SyntaxFactory.Token(SyntaxKind.NamespaceKeyword).WithTrailingTrivia(SyntaxFactory.Space))
            .WithAttributeLists(source.AttributeLists)
            .WithExterns(source.Externs)
            .WithMembers(source.Members)
            .WithModifiers(source.Modifiers)
            .WithSemicolonToken(
                SyntaxFactory.Token(SyntaxKind.SemicolonToken).WithTrailingTrivia(SyntaxFactory.LineFeed))
            .WithUsings(source.Usings)
            .WithLeadingTrivia(source.GetLeadingTrivia());

    private static bool IsSoleTopLevelNamespace(
        CompilationUnitSyntax compilationUnit,
        out NamespaceDeclarationSyntax? sole)
    {
        sole = null;
        if (compilationUnit.Members.Count != 1) return false;
        if (compilationUnit.Members[0] is not NamespaceDeclarationSyntax namespaceDecl) return false;
        // A nested namespace would become a block namespace sharing the file with
        // the rewritten file-scoped one — that combination is a compile error.
        if (NestsAnotherNamespace(namespaceDecl)) return false;

        sole = namespaceDecl;
        return true;
    }

    private static bool NestsAnotherNamespace(NamespaceDeclarationSyntax namespaceDecl)
        => namespaceDecl.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().Any();
}
