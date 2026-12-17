using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Removes a stray <c>;</c> from a statement list, and the one after a type's or block
/// namespace's closing brace (spec § 12).
/// </summary>
/// <remarks>
/// Only an empty statement whose parent is a block goes: as an embedded body
/// (<c>while (Probe()) ;</c>) or after a label (<c>end: ;</c>) the semicolon is the
/// statement the grammar requires. One carrying a comment stays, so no comment is lost.
/// </remarks>
public sealed class RedundantEmptyStatementRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
        => WithoutStraySemicolon(
            (ClassDeclarationSyntax)base
                .VisitClassDeclaration(
                    node)!);

    public override SyntaxNode? VisitEmptyStatement(
        EmptyStatementSyntax node)
    {
        if (IsRemovable(
            node))
        {
            return null;
        }

        return node;
    }

    private static bool IsRemovable(
        EmptyStatementSyntax node)
        => node.Parent is BlockSyntax
            && !HasComment(
                node
                    .GetLeadingTrivia())
            && !HasComment(
                node
                    .GetTrailingTrivia());

    private static bool HasComment(
        SyntaxTriviaList triviaList)
        => triviaList
            .Any(
                CommentTrivia.IsPlain);

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
        => WithoutStraySemicolon(
            (EnumDeclarationSyntax)base
                .VisitEnumDeclaration(
                    node)!);

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
        => WithoutStraySemicolon(
            (InterfaceDeclarationSyntax)base
                .VisitInterfaceDeclaration(
                    node)!);

    public override SyntaxNode? VisitNamespaceDeclaration(
        NamespaceDeclarationSyntax node)
    {
        var namespaceDeclarationSyntax
            = (NamespaceDeclarationSyntax)base
                .VisitNamespaceDeclaration(
                    node)!;

        return IsStrayBodySemicolon(
            namespaceDeclarationSyntax
                .OpenBraceToken,
            namespaceDeclarationSyntax
                .SemicolonToken)
            ? namespaceDeclarationSyntax
                .WithSemicolonToken(
                    default)
            : namespaceDeclarationSyntax;
    }

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
        => WithoutStraySemicolon(
            (RecordDeclarationSyntax)base
                .VisitRecordDeclaration(
                    node)!);

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
        => WithoutStraySemicolon(
            (StructDeclarationSyntax)base
                .VisitStructDeclaration(
                    node)!);

    private static TNode WithoutStraySemicolon<TNode>(
        TNode node)
        where TNode : BaseTypeDeclarationSyntax
        => IsStrayBodySemicolon(
            node
                .OpenBraceToken,
            node
                .SemicolonToken)
            ? (TNode)node
                .WithSemicolonToken(
                    default)
            : node;

    // A bodyless declaration (`record R(int X);`, `class C;`) has no braces and its
    // semicolon is the terminator, so only a semicolon after a real `}` is stray.
    private static bool IsStrayBodySemicolon(
        SyntaxToken openBrace,
        SyntaxToken semicolon)
        => openBrace
            .IsKind(
                SyntaxKind.OpenBraceToken)
            && !openBrace
                .IsMissing
            && semicolon
                .IsKind(
                    SyntaxKind.SemicolonToken)
            && !semicolon
                .IsMissing
            && !semicolon
                .LeadingTrivia
                .Any(
                    CommentTrivia.IsPlainOrDirective)
            && !semicolon
                .TrailingTrivia
                .Any(
                    CommentTrivia.IsPlainOrDirective);
}
