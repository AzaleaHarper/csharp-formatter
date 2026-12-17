using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Drops the parentheses around a lambda's single parameter when they carry nothing:
/// <c>(x) =&gt; x</c> becomes <c>x =&gt; x</c> (spec § 10, § 12).
/// </summary>
/// <remarks>
/// The parentheses stay where the grammar needs them: around a typed parameter, one with
/// a modifier, a default or an attribute, and on a lambda with its own attributes or an
/// explicit return type (CS8916, CS8917). They stay too when a comment or a directive sits
/// inside them, since the simple form has no place for it.
/// </remarks>
public sealed class RedundantLambdaParenthesesRewriter
    : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitParenthesizedLambdaExpression(
        ParenthesizedLambdaExpressionSyntax node)
    {
        node
            = (ParenthesizedLambdaExpressionSyntax)base
                .VisitParenthesizedLambdaExpression(
                    node)!;

        if (!HasRedundantParentheses(
            node))
        {
            return node;
        }

        var parameterList
            = node.ParameterList;

        var parameter
            = parameterList.Parameters[0]
                .WithLeadingTrivia(
                    parameterList
                        .GetLeadingTrivia())
                .WithTrailingTrivia(
                    parameterList
                        .GetTrailingTrivia());

        return SyntaxFactory.SimpleLambdaExpression(
            node.AttributeLists,
            node.Modifiers,
            parameter,
            node.ArrowToken,
            node.Block,
            node.ExpressionBody);
    }

    private static bool HasRedundantParentheses(
        ParenthesizedLambdaExpressionSyntax lambda)
        => lambda is
        {
            AttributeLists.Count: 0,
            ReturnType: null,
            ParameterList:
            {
                Parameters:
                [
                    {
                        AttributeLists.Count: 0,
                        Modifiers.Count: 0,
                        Type: null,
                        Default: null,
                    },
                ],
            } parameterList,
        }
        && !ParenthesesCarryTrivia(
            parameterList);

    // The trivia between `(` and `)` other than the parameter's own, and the parameter's
    // trivia: any comment or directive there has no place once the parentheses go.
    private static bool ParenthesesCarryTrivia(
        ParameterListSyntax parameterList)
        => parameterList
            .DescendantTrivia()
            .Any(
                trivia => !trivia
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia)
                    && !trivia
                        .IsKind(
                            SyntaxKind.EndOfLineTrivia));
}
