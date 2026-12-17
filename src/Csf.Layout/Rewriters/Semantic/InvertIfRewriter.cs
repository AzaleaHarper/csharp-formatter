using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Turns an <c>if</c> whose block body is the whole remainder of a <c>void</c> method or local
/// function into a guard clause, <c>if (!cond) { return; }</c>, followed by the lifted body
/// (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// The <c>if</c> must be the last statement of a method or local function body that returns
/// <c>void</c>, or the inserted <c>return;</c> would skip a statement or not compile; it must
/// have no <c>else</c>; and its condition must be free of side effects, since a mutating
/// condition in a guard would surprise the reader even though it still runs once. A comment or
/// directive on the header or braces has no place in the rebuilt guard, so such an <c>if</c> is
/// left alone.
/// </para>
/// <para>
/// The condition is negated with a single <c>!</c> over a parenthesized copy, never by De
/// Morgan, which is not always the wanted shape; <see cref="StripRedundantParensRewriter"/>
/// runs later in the pipeline and removes the parentheses when redundant. A condition that is
/// already <c>!x</c> over a <c>bool</c> loses its <c>!</c> instead of gaining a second.
/// </para>
/// </remarks>
public sealed class InvertIfRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public InvertIfRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitBlock(
        BlockSyntax node)
    {
        var blockSyntax
            = (BlockSyntax)base
                .VisitBlock(
                    node)!;

        if (!IsInvertibleMethodBody(
            node))
        {
            return blockSyntax;
        }

        return Invert(
            blockSyntax,
            IsBooleanNot(
                TrailingIf(
                    node)!
                    .Condition));
    }

    private bool IsInvertibleMethodBody(
        BlockSyntax originalBlock)
    {
        if (!IsMethodOrLocalFunctionBody(
            originalBlock))
        {
            return false;
        }

        if (TrailingIf(
                originalBlock) is not IfStatementSyntax trailingIf)
        {
            return false;
        }

        if (!IsInvertibleIf(
            trailingIf))
        {
            return false;
        }

        if (LiftedLocalScope
            .LiftingCollides(
                originalBlock,
                trailingIf,
                trailingIf
                    .Statement))
        {
            return false;
        }

        return ReturnsVoid(
            originalBlock
                .Parent);
    }

    private static bool IsMethodOrLocalFunctionBody(
        BlockSyntax block)
        => block
            .Parent is MethodDeclarationSyntax
                or LocalFunctionStatementSyntax;

    private static IfStatementSyntax? TrailingIf(
        BlockSyntax block)
        => block.Statements.LastOrDefault() as IfStatementSyntax;

    private static bool IsInvertibleIf(
        IfStatementSyntax ifStatement)
        => ifStatement
            .Else is null
            && HasNonEmptyBlockBody(
                ifStatement)
            && !ConditionHasSideEffects(
                ifStatement
                    .Condition)
            && !DiscardsCommentOrDirective(
                ifStatement);

    // An empty body has no remainder to de-nest; inverting it would leave a guard with nothing
    // after it.
    private static bool HasNonEmptyBlockBody(
        IfStatementSyntax ifStatement)
        => ifStatement
            .Statement is BlockSyntax
        {
            Statements.Count: > 0
        };

    private static bool ConditionHasSideEffects(
        ExpressionSyntax condition)
        => condition
            .DescendantNodesAndSelf()
            .Any(
                IsSideEffectingNode);

    private static bool IsSideEffectingNode(
        SyntaxNode node)
        => node is InvocationExpressionSyntax
            or ObjectCreationExpressionSyntax
            or AssignmentExpressionSyntax
            or AwaitExpressionSyntax
            or PostfixUnaryExpressionSyntax
            || node is PrefixUnaryExpressionSyntax prefixUnary
                && IsMutatingPrefix(
                    prefixUnary);

    private static bool IsMutatingPrefix(
        PrefixUnaryExpressionSyntax prefixUnary)
        => prefixUnary
            .IsKind(
                SyntaxKind.PreIncrementExpression)
            || prefixUnary
                .IsKind(
                    SyntaxKind.PreDecrementExpression);

    // The header is rebuilt and the body's braces dissolve, so a comment on those tokens would
    // be lost, and a lost comment makes CommentConservation refuse the whole file.
    private static bool DiscardsCommentOrDirective(
        IfStatementSyntax ifStatement)
    {
        var block
            = (BlockSyntax)ifStatement
                .Statement;

        SyntaxToken[] rebuiltTokens =
        [
            ifStatement
                .OpenParenToken,
            ifStatement
                .CloseParenToken,
            block
                .OpenBraceToken,
            block
                .CloseBraceToken,
        ];

        return ifStatement
            .IfKeyword
            .TrailingTrivia
            .Any(
                CommentTrivia.IsPlainOrDirective)
            || ifStatement
                .Condition
                .GetLeadingTrivia()
                .Any(
                    CommentTrivia.IsPlainOrDirective)
            || ifStatement
                .Condition
                .GetTrailingTrivia()
                .Any(
                    CommentTrivia.IsPlainOrDirective)
            || rebuiltTokens
                .Any(
                    static token => token
                        .LeadingTrivia
                        .Any(
                            CommentTrivia.IsPlainOrDirective)
                        || token
                            .TrailingTrivia
                            .Any(
                                CommentTrivia.IsPlainOrDirective));
    }

    private bool ReturnsVoid(
        SyntaxNode? methodOrLocalFunction)
    {
        if (methodOrLocalFunction is null)
        {
            return false;
        }

        var iSymbol
            = _model
                .GetDeclaredSymbol(
                    methodOrLocalFunction);

        return iSymbol is IMethodSymbol
        {
            ReturnsVoid: true
        };
    }

    private static BlockSyntax Invert(
        BlockSyntax block,
        bool conditionIsBooleanNot)
    {
        var trailingIf
            = (IfStatementSyntax)block
                .Statements[^1];

        var blockSyntax
            = (BlockSyntax)trailingIf
                .Statement;

        var guard
            = BuildGuard(
                conditionIsBooleanNot,
                trailingIf);

        IEnumerable<StatementSyntax> liftedBody
            = blockSyntax
                .Statements;

        var rewrittenStatements
            = block
                .Statements
                .RemoveAt(
                    block.Statements.Count - 1)
                .Add(
                    guard)
                .AddRange(
                    liftedBody);

        return block
            .WithStatements(
                rewrittenStatements);
    }

    private static IfStatementSyntax BuildGuard(
        bool conditionIsBooleanNot,
        IfStatementSyntax trailingIf)
    {
        // The original condition node is reused rather than normalized: NormalizeWhitespace
        // mis-spaces relational patterns (`is >` becomes `is>`).
        var expressionSyntax
            = conditionIsBooleanNot
                && trailingIf
                    .Condition is PrefixUnaryExpressionSyntax logicalNot
                ? WithoutNot(
                    logicalNot)
                : Negate(
                    trailingIf
                        .Condition);

        var ifStatementSyntax
            = (IfStatementSyntax)ParseStatement(
                """if (x) { return; }""");

        return ifStatementSyntax
            .WithCondition(
                expressionSyntax)
            .WithLeadingTrivia(
                trailingIf
                    .GetLeadingTrivia());
    }

    // The operand's own parentheses go too: the guard of `if (!(a && b))` is `if (a && b)`.
    private static ExpressionSyntax WithoutNot(
        PrefixUnaryExpressionSyntax logicalNot)
    {
        var operand
            = logicalNot
                .Operand;

        while (operand is ParenthesizedExpressionSyntax parenthesized)
        {
            operand
                = parenthesized
                    .Expression;
        }

        return operand
            .WithoutTrivia();
    }

    // The operand is parenthesized unless it binds tighter than `!` already, so `a && b` does
    // not become `!a && b`.
    private static PrefixUnaryExpressionSyntax Negate(
        ExpressionSyntax condition)
    {
        var bareCondition
            = condition
                .WithoutTrivia();

        var operand
            = NeedsParenthesesUnderNot(
                condition)
                ? ParenthesizedExpression(
                    bareCondition)
                : bareCondition;

        return PrefixUnaryExpression(
            SyntaxKind.LogicalNotExpression,
            operand);
    }

    private static bool NeedsParenthesesUnderNot(
        ExpressionSyntax condition)
        => condition is not (IdentifierNameSyntax
            or MemberAccessExpressionSyntax
            or InvocationExpressionSyntax
            or ElementAccessExpressionSyntax
            or LiteralExpressionSyntax
            or ParenthesizedExpressionSyntax
            or ThisExpressionSyntax
            or PrefixUnaryExpressionSyntax);

    // Only a `bool` operand: a type with its own `!` operator may have no conversion to `bool`,
    // and `if (x)` would not compile.
    private bool IsBooleanNot(
        ExpressionSyntax condition)
        => condition is PrefixUnaryExpressionSyntax logicalNot
            && logicalNot
                .IsKind(
                    SyntaxKind.LogicalNotExpression)
            && _model
                .GetTypeInfo(
                    logicalNot
                        .Operand)
                .Type
                ?.SpecialType
                == SpecialType.System_Boolean;
}
