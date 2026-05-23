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
/// Only the exact namespace shape that <see cref="FileScopedNamespaceRewriter"/>
/// converts is hoisted — a sole top-level namespace that does NOT nest another
/// namespace (see <see cref="NamespaceShape.IsSoleTopLevelNamespace"/>).
/// Multi-namespace files keep per-namespace usings (each namespace stays
/// block-scoped); a nested namespace is left alone because hoisting a body-level
/// using out of it would change the using's resolution scope from
/// namespace-relative to global and break compilation (CS0246).
/// </summary>
public sealed class NamespaceUsingsPreserveRewriter
    : CSharpSyntaxRewriter
{
    // A hoisted using carried the namespace body's +1 indentation as leading
    // trivia; the renderer re-derives all whitespace, so strip it to a single
    // leading newline so the raw tree reads cleanly before layout runs.
    private static IEnumerable<UsingDirectiveSyntax> NormalizeLeadingTrivia(
        SyntaxList<UsingDirectiveSyntax> usings)
        => usings
            .Select(
                u =>
                    u
                        .WithLeadingTrivia(
                            SyntaxFactory.LineFeed)
                        .WithTrailingTrivia(
                            SyntaxFactory.LineFeed));

    public override SyntaxNode? VisitCompilationUnit(
        CompilationUnitSyntax node)
    {
        if (!NamespaceShape.IsSoleTopLevelNamespace(
            node,
            out NamespaceDeclarationSyntax? namespaceDecl))
        {
            return base
                .VisitCompilationUnit(
                    node);
        }

        if (namespaceDecl!.Usings.Count == 0)
        {
            return base
                .VisitCompilationUnit(
                    node);
        }

        var namespaceDeclarationSyntax
            = namespaceDecl
                .WithUsings(
                    default);

        return node
            .WithUsings(
                node
                    .Usings
                    .AddRange(
                        NormalizeLeadingTrivia(
                            namespaceDecl
                                .Usings)))
            .WithMembers(
                SyntaxFactory.SingletonList<MemberDeclarationSyntax>(
                    namespaceDeclarationSyntax));
    }
}
