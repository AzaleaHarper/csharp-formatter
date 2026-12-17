using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The one wrapping predicate. Every layout decision (the <c>=</c> clause, an
/// expression body, a <c>return</c>, a switch-expression arm) asks <see cref="Wraps"/>,
/// so the whole formatter agrees on what a wrapping expression is.
/// </summary>
internal static class ExpressionWrapping
{
    /// <summary>
    /// Returns true for an atom (spec § 3): a literal, an identifier, <c>default</c>,
    /// <c>typeof</c>, <c>sizeof</c>, <c>nameof</c>, a single member access or an
    /// argument-free static call. An atom keeps one line in argument and initializer
    /// positions where anything deeper wraps.
    /// </summary>
    internal static bool IsValueAtom(
        ExpressionSyntax expression)
        => expression switch
        {
            IdentifierNameSyntax
                or LiteralExpressionSyntax
                or DefaultExpressionSyntax
                or TypeOfExpressionSyntax
                or SizeOfExpressionSyntax
                or ThisExpressionSyntax => true,
            MemberAccessExpressionSyntax
            {
                Expression: not (MemberAccessExpressionSyntax
                    or InvocationExpressionSyntax
                    or ConditionalAccessExpressionSyntax)
            } => true,
            InvocationExpressionSyntax invocation
                when InvocationVisitor.IsCompileTimeOperator(invocation) =>
                    true,
            InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Expression: not (MemberAccessExpressionSyntax
                        or InvocationExpressionSyntax
                        or ConditionalAccessExpressionSyntax)
                },
                ArgumentList.Arguments.Count: 0
            } => true,
            _ => false,
        };

    /// <summary>
    /// True when <paramref name="expression"/> renders on more than one line under the
    /// unified wrapping rule.
    /// </summary>
    public static bool Wraps(
        ExpressionSyntax expression)
        => expression switch
        {
            AwaitExpressionSyntax @await => HasInlineCommentLabeledArguments(
                @await),
            BinaryExpressionSyntax binary =>
                IsAlwaysChoppedOperator(
                    binary.Kind())
                || CountBinaryOperators(binary) >= 2
                || AnyOperandCarriesSameLineTrailingComment(
                    binary)
                || BinaryExpressionVisitor
                    .HasCommentBeforeAnOperator(
                        binary),
            ConditionalAccessExpressionSyntax conditionalAccess =>
                ConditionalAccessVisitor
                    .WouldChop(
                        conditionalAccess),
            ConditionalExpressionSyntax => true,
            InvocationExpressionSyntax invocation =>
                ChainWraps(
                    invocation)
                || HasInlineCommentLabeledArguments(
                    invocation)
                || HasComplexArgument(
                    invocation.ArgumentList),
            BaseObjectCreationExpressionSyntax creation =>
                HasComplexArgument(
                    creation.ArgumentList)
                || creation
                    .Initializer is
                {
                    Expressions.Count: > 0
                },
            ParenthesizedExpressionSyntax parenthesized => Wraps(
                parenthesized.Expression),
            PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.LogicalNotExpression
            } logicalNot => Wraps(
                logicalNot.Operand),
            // Never flat text: the normalized text of an anonymous method's block puts
            // `delegate`, `{` and `}` on three lines however short the body.
            AnonymousMethodExpressionSyntax => true,
            LambdaExpressionSyntax lambda => LambdaBodyWraps(
                lambda),
            MemberAccessExpressionSyntax memberAccess => ChainWraps(
                memberAccess),
            SwitchExpressionSyntax => true,
            IsPatternExpressionSyntax isPattern =>
                PatternVisitor
                    .HoldsALineComment(
                        isPattern.Pattern),
            _ => false,
        };

    /// <summary>
    /// Returns true when <paramref name="expression"/> is a call, possibly under one
    /// <c>await</c>, whose argument list carries an inline block-comment label
    /// (<c>/* checkOnly: */ false</c>); the flat renderer mangles such a list, so it must
    /// chop (<see cref="ArgumentListVisitor.HasInlineCommentLabeledArguments"/>).
    /// </summary>
    private static bool HasInlineCommentLabeledArguments(
        ExpressionSyntax expression)
        => expression switch
        {
            AwaitExpressionSyntax @await => HasInlineCommentLabeledArguments(
                @await.Expression),
            InvocationExpressionSyntax
            {
                ArgumentList: { } argumentList
            } =>
                ArgumentListVisitor
                    .HasInlineCommentLabeledArguments(
                        argumentList),
            _ => false,
        };

    /// <summary>
    /// Returns true for <c>&amp;&amp;</c>, <c>||</c> and <c>??</c>, whose chains chop
    /// from one operator (spec § 3); every other binary keeps the two-operator rule.
    /// </summary>
    private static bool IsAlwaysChoppedOperator(
        SyntaxKind syntaxKind)
        => syntaxKind is SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression
            or SyntaxKind.CoalesceExpression;

    /// <summary>
    /// Returns true when any operand of the same-kind chain rooted at
    /// <paramref name="binary"/> carries a same-line trailing comment. The flat path
    /// cannot render one (a line comment would swallow the rest of the expression), so
    /// such a binary takes the wrapped path, whose per-operand splice preserves it.
    /// </summary>
    private static bool AnyOperandCarriesSameLineTrailingComment(
        BinaryExpressionSyntax binary)
    {
        var syntaxKind
            = binary
                .Kind();

        ExpressionSyntax expression
            = binary;

        while (expression is BinaryExpressionSyntax inner
            && inner
                .IsKind(
                    syntaxKind))
        {
            if (CommentVisitor
                .HasSameLineTrailingComment(
                    inner
                        .Right
                        .GetLastToken()))
            {
                return true;
            }

            expression
                = inner
                    .Left;
        }

        return CommentVisitor
            .HasSameLineTrailingComment(
                expression.GetLastToken());
    }

    /// <summary>
    /// Returns true when the chain rooted at <paramref name="expression"/> chops at least
    /// one link. Defers to <see cref="ChainChop.TryBuild"/>, the code that renders the
    /// chop, so the predicate cannot disagree with the renderer.
    /// </summary>
    private static bool ChainWraps(
        ExpressionSyntax expression)
        => ChainChop.TryBuild(expression) is not null;

    private static bool LambdaBodyWraps(
        LambdaExpressionSyntax lambda)
        => lambda
            .Body switch
        {
            BlockSyntax => true,
            ExpressionSyntax expression => WrapsAsLambdaBody(
                expression),
            _ => false,
        };

    /// <summary>
    /// Returns true when <paramref name="body"/> wraps as a lambda's expression body. The
    /// chain rule is looser than <see cref="Wraps"/>: a single one-deep access or call
    /// (<c>x =&gt; x.Id</c>) stays on the lambda's line (spec § 10) although a standalone
    /// value-receiver link chops; only a chain of two or more links wraps.
    /// </summary>
    public static bool WrapsAsLambdaBody(
        ExpressionSyntax body)
        => body switch
        {
            InvocationExpressionSyntax invocation =>
                ChainChop.LinkCount(invocation) >= 2
                || HasComplexArgument(
                    invocation.ArgumentList),
            MemberAccessExpressionSyntax => ChainChop.LinkCount(body) >= 2,
            BinaryExpressionSyntax binary => !IsSmallLambdaBinary(
                binary),
            _ => Wraps(
                body),
        };

    /// <summary>
    /// Returns true when an argument is complex (spec § 3): a call that itself takes
    /// arguments, an object creation, a collection expression or a block-bodied lambda.
    /// Such a list chops one argument per line even where a simple list stays flat.
    /// </summary>
    private static bool HasComplexArgument(
        BaseArgumentListSyntax? argumentList)
        => argumentList is not null
            && argumentList
                .Arguments
                .Any(
                    argument =>
                        argument
                            .Expression switch
                        {
                            // `nameof(x)` is an atom (spec § 3), not a call.
                            InvocationExpressionSyntax nameOf when InvocationVisitor
                                .IsCompileTimeOperator(
                                    nameOf) => false,
                            InvocationExpressionSyntax
                            {
                                ArgumentList.Arguments.Count: > 0
                            } => true,
                            BaseObjectCreationExpressionSyntax => true,
                            CollectionExpressionSyntax => true,
                            LambdaExpressionSyntax
                            {
                                Body: BlockSyntax
                            } => true,
                            _ => false,
                        });

    /// <summary>
    /// Returns true for the one lambda body the chop-always rule leaves on its line
    /// (spec § 3): exactly one binary operator whose operands are each at most one
    /// member deep (<c>x =&gt; x.A &amp;&amp; x.B</c>).
    /// </summary>
    private static bool IsSmallLambdaBinary(
        BinaryExpressionSyntax binary)
        => CountBinaryOperators(binary) == 1
            && IsShallowOperand(
                binary.Left)
            && IsShallowOperand(
                binary.Right);

    private static int CountBinaryOperators(
        ExpressionSyntax expression)
    {
        if (expression is not BinaryExpressionSyntax binary)
        {
            return 0;
        }

        return 1
            + CountBinaryOperators(
                binary.Left)
            + CountBinaryOperators(
                binary.Right);
    }

    private static bool IsShallowOperand(
        ExpressionSyntax expression)
        => expression switch
        {
            IdentifierNameSyntax
                or LiteralExpressionSyntax
                or DefaultExpressionSyntax => true,
            MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax
                    or ThisExpressionSyntax
            } => true,
            _ => false,
        };
}
