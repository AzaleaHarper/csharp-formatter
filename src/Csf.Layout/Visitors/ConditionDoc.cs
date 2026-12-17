using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out the parenthesized expression of a statement header (<c>if</c>, <c>while</c>,
/// <c>do</c>, <c>switch</c>, <c>lock</c>, <c>catch ... when</c>, the source of a
/// <c>foreach</c>, the resource of a <c>using</c>): the expression as it is laid out anywhere
/// else, starting on the keyword's line with its continuation lines one level in from that
/// line (spec § 3).
/// </summary>
internal static class ConditionDoc
{
    /// <summary>
    /// Builds the <c>(expression)</c> Doc from the statement's <c>(</c> and its expression.
    /// </summary>
    public static Doc Build(
        SyntaxToken openParen,
        ExpressionSyntax expression)
        => CommentVisitor.TokenThen(
            "(",
            openParen,
            new DocConcat(
                [
                    Content(
                        expression),
                    new DocText(
                        ")"),
                ]));

    /// <summary>
    /// The expression inside a header's parentheses. A list, a chain, an operator chain and a
    /// ternary already put their continuation lines one level in from the line they start on;
    /// a construct that opens a brace block on its first line puts the block at that line's
    /// indent, so inside a header it is indented once more and the block stands apart from
    /// the body's braces below, its operator lines sharing that level as on a statement's
    /// continuation line (spec § 3).
    /// </summary>
    public static Doc Content(
        ExpressionSyntax expression)
        => OpensABlockOnItsFirstLine(
            expression)
        ? new DocIndent(
            1,
            ExpressionVisitor.BuildOnContinuationLine(
                expression))
        : ExpressionVisitor.Build(
            expression);

    // A construct whose first line ends in an opener that an Allman block follows: the block
    // sits at the first line's indent. Seen through the first operand of an operator chain
    // or a ternary's condition, whose first line it shares, and through either operand of a
    // pair, which is one line (spec § 3).
    private static bool OpensABlockOnItsFirstLine(
        ExpressionSyntax expression)
        => expression switch
        {
            BaseObjectCreationExpressionSyntax
            {
                Initializer.Expressions.Count: > 0,
            } => true,
            AnonymousObjectCreationExpressionSyntax
            {
                Initializers.Count: > 0,
            } => true,
            ArrayCreationExpressionSyntax
            {
                Initializer: not null,
            } => true,
            StackAllocArrayCreationExpressionSyntax
            {
                Initializer: not null,
            } => true,
            ImplicitArrayCreationExpressionSyntax
                or ImplicitStackAllocArrayCreationExpressionSyntax
                or InitializerExpressionSyntax
                or SwitchExpressionSyntax => true,
            CollectionExpressionSyntax
            {
                Elements.Count: > 0,
            } => true,
            WithExpressionSyntax
            {
                Initializer.Expressions.Count: > 0,
            } => true,
            IsPatternExpressionSyntax
            {
                Pattern: RecursivePatternSyntax
                {
                    PropertyPatternClause.Subpatterns.Count: > 0,
                }
                    or ListPatternSyntax
                    {
                        Patterns.Count: > 0,
                    },
            } => true,
            // `value is int[] [1, 2]`: the list pattern parses as the array type's last rank.
            BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.IsExpression,
                Right: TypeSyntax type,
            }
                when ArrayTypeListPatternVisitor.IsArrayTypeListPattern(
                    type)
                => true,
            BinaryExpressionSyntax binary => OpensABlockOnItsFirstLine(
                binary.Left)
                || Pairs.IsPair(
                    binary)
                    && OpensABlockOnItsFirstLine(
                        binary.Right),
            ConditionalExpressionSyntax ternary => OpensABlockOnItsFirstLine(
                ternary.Condition),
            AssignmentExpressionSyntax assignment => OpensABlockOnItsFirstLine(
                assignment.Left),
            // `!(o is [1, 2])`: the operator and the parenthesis share the block's first line.
            PrefixUnaryExpressionSyntax prefix => OpensABlockOnItsFirstLine(
                prefix.Operand),
            ParenthesizedExpressionSyntax parenthesized => OpensABlockOnItsFirstLine(
                parenthesized.Expression),
            _ => false,
        };
}
