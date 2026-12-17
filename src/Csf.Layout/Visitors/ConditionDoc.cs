using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out the parenthesized condition of an <c>if</c>, <c>while</c> or <c>do</c>: a
/// compound <c>&amp;&amp;</c>/<c>||</c> condition chops at any width, the first operand
/// on the keyword line and each operator starting its own line (spec § 3).
/// </summary>
/// <remarks>
/// The chop descends only through operators of the same kind as the top one, so
/// <c>a &amp;&amp; b || c</c> chops at the outer <c>||</c> alone and the precedence
/// grouping stays visible.
/// </remarks>
internal static class ConditionDoc
{
    /// <summary>
    /// Builds the <c>(cond)</c> Doc from the statement's <c>(</c> and its condition.
    /// </summary>
    public static Doc Build(
        SyntaxToken openParen,
        ExpressionSyntax condition)
        => CommentVisitor
            .TokenThen(
                "(",
                openParen,
                AfterOpenParen(
                    condition));

    private static Doc AfterOpenParen(
        ExpressionSyntax condition)
    {
        // A layout built here as text, not through the expression visitors, must itself
        // carry the comment the condition owns after its last token, before the `)`.
        if (IsCompoundLogical(condition))
        {
            return new DocConcat(
                [
                    BuildChoppedCondition(
                        condition),
                    CommentVisitor
                        .OwnedTrailingComment(
                            condition),
                    new DocText(
                        ")"),
                ]);
        }

        if (condition is IsPatternExpressionSyntax isPattern)
        {
            // The content sits one level in so a chopped pattern's brace block lands two
            // levels from the statement; the expression itself starts on the keyword's
            // line, one level out from that content.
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
                            condition),
                    new DocText(
                        ")"),
                ]);
        }

        if (IsArrayTypeListPatternCondition(condition))
        {
            // Roslyn parses `value is int[] [1, 2, ..]` as an array type whose last rank
            // carries the elements; the list chops like any other, two levels in.
            return new DocConcat(
                [
                    new DocIndent(
                        1,
                        ExpressionVisitor
                            .Build(
                                condition)),
                    new DocText(
                        ")"),
                ]);
        }

        if (TryUnwrapCompound(condition, out var openText, out var compound))
        {
            return WrappedChop(
                compound,
                condition,
                openText);
        }

        if (condition is PrefixUnaryExpressionSyntax)
        {
            // NormalizeWhitespace mis-renders a pattern inside a negation (`is >` becomes
            // `is>`), so the visitors build it token by token.
            return new DocConcat(
                [
                    ExpressionVisitor
                        .Build(
                            condition),
                    new DocText(
                        ")"),
                ]);
        }

        return FlatWhileItFits
            .Build(
                condition,
                new DocConcat(
                    [
                        new DocText(
                            NormalizedText
                                .SafeFlatText(
                                    condition)),
                        CommentVisitor
                            .OwnedTrailingComment(
                                condition),
                        new DocText(
                            ")"),
                    ]),
                () =>
                    new DocConcat(
                        [
                            ExpressionVisitor
                                .Build(
                                    condition),
                            new DocText(
                                ")")
                        ]));
    }

    private static bool IsArrayTypeListPatternCondition(
        ExpressionSyntax condition)
        => condition is BinaryExpressionSyntax
        {
            RawKind: (int)SyntaxKind.IsExpression,
            Right: TypeSyntax type
        }
            && ArrayTypeListPatternVisitor
                .IsArrayTypeListPattern(
                    type);

    private static DocConcat WrappedChop(
        ExpressionSyntax compound,
        ExpressionSyntax condition,
        string openText)
        => new DocConcat(
            [
                new DocText(
                    openText),
                BuildChoppedCondition(
                    compound),
                CommentVisitor
                    .OwnedTrailingComment(
                        compound),
                new DocText(
                    ")"),
                CommentVisitor
                    .OwnedTrailingComment(
                        condition),
                new DocText(
                    ")"),
            ]);

    private static DocIndent BuildChoppedCondition(
        ExpressionSyntax condition)
    {
        var operands
            = FlattenCompound(
                condition);

        // The last operand's trailing comment is the condition's own, which the caller
        // prints before the `)`.
        List<Doc> docList
            = new(
                operands.Count * 4)
            {
                BuildOperand(
                    operands[0].Operand)
            };

        for (
            var index = 1;
            index < operands.Count;
            index++)
        {
            docList
                .Add(
                    CommentVisitor
                        .SameLineTrailingComments(
                            operands[index - 1]
                                .Operand
                                .GetLastToken()));

            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            // A comment above the operator may sit on the operator token or at the start of
            // the operand after it.
            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            operands[index].Operator!.Value));

            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            operands[index]
                                .Operand
                                .GetFirstToken()));

            docList
                .Add(
                    new DocText(
                        $"{operands[index]
                            .Operator!
                            .Value
                            .ValueText} "));

            docList
                .Add(
                    BuildOperand(
                        operands[index].Operand));
        }

        return new DocIndent(
            1,
            new DocConcat(
                docList));
    }

    private static List<(SyntaxToken? Operator, ExpressionSyntax Operand)> FlattenCompound(
        ExpressionSyntax condition)
    {
        // Only operators of the top one's kind are flattened, so `(a && b) || c` chops at
        // the `||` alone. The first entry has no operator.
        var syntaxKind
            = ((BinaryExpressionSyntax)condition)
                .Kind();

        Stack<(SyntaxToken? Operator, ExpressionSyntax Operand)> stack
            = new();

        var expressionSyntax
            = condition;

        while (expressionSyntax is BinaryExpressionSyntax binary
            && binary
                .IsKind(
                    syntaxKind))
        {
            stack
                .Push(
                    (
                        binary
                            .OperatorToken,
                        binary
                            .Right));

            expressionSyntax
                = binary
                    .Left;
        }

        List<(SyntaxToken? Operator, ExpressionSyntax Operand)> operands
            = new(
                stack.Count + 1)
            {
                (
                    null,
                    expressionSyntax),
            };

        operands
            .AddRange(
                stack);

        return operands;
    }

    // An operand that wraps (a chopping call or chain) goes through the expression visitors
    // so its own lists chop; a simple one stays flat text while its line fits.
    private static Doc BuildOperand(
        ExpressionSyntax operand)
    {
        if (IsLogicalSubGroup(operand))
        {
            // The sub-group stays on one line to keep the precedence grouping visible. One
            // holding a `//` comment cannot be text: the text would carry the source's line
            // break and indentation.
            return CommentVisitor
                .HasNothingButWhitespaceInside(
                    operand)
                ? new DocText(
                    NormalizedText
                        .SafeFlatText(
                            operand))
                : BuildLogicalSubGroup(
                    operand);
        }

        if (ExpressionWrapping.Wraps(operand))
        {
            return ExpressionVisitor
                .BuildBodyLevelInline(
                    operand);
        }

        return operand is BinaryExpressionSyntax binary
            ? BinaryExpressionVisitor
                .BuildInline(
                    binary)
            : FlatWhileItFits
                .Build(
                    operand,
                    new DocText(
                        NormalizedText
                            .SafeFlatText(
                                operand)),
                    () => ExpressionVisitor.BuildBodyLevelInline(operand));
    }

    private static bool IsLogicalSubGroup(
        ExpressionSyntax operand)
        => operand switch
        {
            ParenthesizedExpressionSyntax parenthesized => IsLogicalSubGroup(
                parenthesized.Expression),
            BinaryExpressionSyntax binary => IsLogicalOperator(
                binary),
            _ => false,
        };

    private static Doc BuildLogicalSubGroup(
        ExpressionSyntax operand)
        => operand switch
        {
            ParenthesizedExpressionSyntax parenthesized =>
                new DocConcat(
                    [
                        new DocText(
                            "("),
                        BuildLogicalSubGroup(
                            parenthesized.Expression),
                        new DocText(
                            ")"),
                    ]),
            BinaryExpressionSyntax binary =>
                BinaryExpressionVisitor
                    .BuildInline(
                        binary),
            _ =>
                new DocText(
                    NormalizedText
                        .SafeFlatText(
                            operand)),
        };

    /// <summary>
    /// True for a condition that chops at any width: a compound <c>&amp;&amp;</c>/<c>||</c>,
    /// bare, parenthesized or negated (<c>!(a &amp;&amp; b)</c>).
    /// </summary>
    public static bool IsCompound(
        ExpressionSyntax condition)
        => IsCompoundLogical(
            condition)
            || TryUnwrapCompound(
                condition,
                out _,
                out _);

    // A compound seen through a wrapper the chop keeps: a redundant pair of parentheses or
    // a negation's. `openText` is the wrapper's opening text.
    private static bool TryUnwrapCompound(
        ExpressionSyntax condition,
        out string openText,
        out ExpressionSyntax compound)
    {
        if (condition is PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.LogicalNotExpression,
                Operand: ParenthesizedExpressionSyntax negatedParenthesized
            }
            && IsCompoundLogical(negatedParenthesized.Expression))
        {
            openText
                = "!(";

            compound
                = negatedParenthesized
                    .Expression;

            return true;
        }

        if (condition is ParenthesizedExpressionSyntax parenthesized
            && IsCompoundLogical(parenthesized.Expression))
        {
            openText
                = "(";

            compound
                = parenthesized
                    .Expression;

            return true;
        }

        openText
            = "";

        compound
            = condition;

        return false;
    }

    private static bool IsCompoundLogical(
        ExpressionSyntax expression)
        => expression is BinaryExpressionSyntax binary
            && IsLogicalOperator(
                binary);

    private static bool IsLogicalOperator(
        BinaryExpressionSyntax binary)
        => binary
            .IsKind(
                SyntaxKind.LogicalAndExpression)
            || binary
                .IsKind(
                    SyntaxKind.LogicalOrExpression);
}
