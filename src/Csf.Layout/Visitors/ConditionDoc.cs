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
        => CommentVisitor
            .TokenThen(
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
    /// the body's braces below (spec § 3).
    /// </summary>
    public static Doc Content(
        ExpressionSyntax expression)
    {
        if (expression is IsPatternExpressionSyntax isPattern)
        {
            // The pattern's `{` goes one level in while its `and`/`or` continuation, which
            // the pattern indents itself, stays at that same level.
            return new DocConcat(
                [
                    new DocIndent(
                        1,
                        IsPatternExpressionVisitor
                            .Build(
                                firstLineIndent: -1,
                                isPattern: isPattern)),
                    CommentVisitor
                        .OwnedTrailingComment(
                            isPattern),
                ]);
        }

        var doc
            = ExpressionVisitor
                .Build(
                    expression);

        return OpensABlockOnItsFirstLine(
            expression)
            ? new DocIndent(
                1,
                doc)
            : doc;
    }

    // A construct whose first line ends in an opener that an Allman block follows: the block
    // sits at the first line's indent. Seen through the first operand of an operator chain
    // or a ternary's condition, whose first line it shares.
    private static bool OpensABlockOnItsFirstLine(
        ExpressionSyntax expression)
        => expression switch
        {
            BaseObjectCreationExpressionSyntax
            {
                Initializer.Expressions.Count: > 0
            } => true,
            AnonymousObjectCreationExpressionSyntax
            {
                Initializers.Count: > 0
            } => true,
            ArrayCreationExpressionSyntax
            {
                Initializer: not null
            } => true,
            ImplicitArrayCreationExpressionSyntax
                or InitializerExpressionSyntax
                or SwitchExpressionSyntax => true,
            WithExpressionSyntax
            {
                Initializer.Expressions.Count: > 0
            } => true,
            IsPatternExpressionSyntax
            {
                Pattern: RecursivePatternSyntax
                {
                    PropertyPatternClause.Subpatterns.Count: > 0
                }
            } => true,
            // `value is int[] [1, 2]`: the list pattern parses as the array type's last rank.
            BinaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.IsExpression,
                Right: TypeSyntax type
            }
                when ArrayTypeListPatternVisitor
                    .IsArrayTypeListPattern(
                        type)
                => true,
            BinaryExpressionSyntax binary => OpensABlockOnItsFirstLine(
                binary
                    .Left),
            ConditionalExpressionSyntax ternary => OpensABlockOnItsFirstLine(
                ternary
                    .Condition),
            AssignmentExpressionSyntax assignment => OpensABlockOnItsFirstLine(
                assignment
                    .Left),
            _ => false,
        };
}
