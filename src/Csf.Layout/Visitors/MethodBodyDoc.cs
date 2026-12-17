using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Renders the body of a function-shaped member (method, constructor, destructor, operator):
/// <c>;</c> for a body-less declaration, <c>{ }</c> inline for an empty block, an Allman block
/// otherwise (spec § 5), and an expression body kept as written (spec § 6).
/// </summary>
internal static class MethodBodyDoc
{
    public static Doc Build(
        BaseMethodDeclarationSyntax member)
        => BuildBody(
            member
                .Body,
            member
                .ExpressionBody,
            member
                .SemicolonToken);

    /// <summary>
    /// Renders a body from its parts, so that a <c>LocalFunctionStatementSyntax</c> (not a
    /// <see cref="BaseMethodDeclarationSyntax"/>) shares the same rules.
    /// </summary>
    public static Doc BuildBody(
        BlockSyntax? body,
        ArrowExpressionClauseSyntax? expressionBody,
        SyntaxToken semicolonToken)
    {
        if (expressionBody is { } arrow)
        {
            return BuildExpressionBody(
                arrow);
        }

        if (body is null
            && semicolonToken
                .IsKind(
                    SyntaxKind.SemicolonToken))
        {
            return new DocText(
                ";");
        }

        return BlockVisitor
            .BuildFunctionBody(
                body!);
    }

    private static DocIndent BuildExpressionBody(
        ArrowExpressionClauseSyntax expressionBody)
        => ExpressionBodyDoc
            .IndentedArrowLine(
                expressionBody);
}
