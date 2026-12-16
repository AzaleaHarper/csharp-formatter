using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Shared layout for a parenthesized condition expression — the <c>(cond)</c> portion
/// of an <c>if</c>, <c>while</c>, or <c>do…while</c>. Spec § 4.3 (compound
/// <c>&amp;&amp;</c>/<c>||</c> conditions chop_always with operator at line start, first
/// operand on the keyword line).
/// </summary>
/// <remarks>
/// Extracted from <see cref="IfStatementVisitor"/> so that
/// <see cref="LoopStatementVisitor"/> can share the chop machinery for <c>while</c> and
/// <c>do…while</c> conditions. <c>for</c>'s condition is part of a tri-clause header
/// rendered inline and does NOT route through here.
/// <para>
/// Compound conditions are detected by walking the left-associative tree of
/// <c>&amp;&amp;</c>/<c>||</c> binary expressions. With two or more operands the rule
/// is chop_always: the first operand sits on the keyword line, each subsequent operand
/// starts a new line at +1 indent with the operator at line start. The walk only
/// descends through operators of the SAME kind as the top, so <c>a &amp;&amp; b || c</c>
/// (parsed as <c>(a &amp;&amp; b) || c</c>) chops at the OUTER <c>||</c> only —
/// preserving the precedence grouping visually.
/// </para>
/// </remarks>
internal static class ConditionDoc
{
    /// <summary>
    /// Builds the parenthesized condition Doc from the statement's <c>(</c> and its condition.
    /// Returns <c>"(cond)"</c> inline for a
    /// simple condition; for a compound <c>&amp;&amp;</c>/<c>||</c> condition returns
    /// <c>"(first\n    && second\n    || third)"</c> with chop_always applied.
    /// </summary>
    public static Doc Build(
        SyntaxToken openParen,
        ExpressionSyntax condition)
        // A comment after the `(` stays where it was written (`(/* why */ ready)`); after a
        // `//` comment the condition goes below it, one level in (#384).
        => CommentVisitor
            .TokenThen(
                "(",
                openParen,
                AfterOpenParen(
                    condition));

    /// <summary>
    /// The condition and its <c>)</c>: everything after the <c>(</c>.
    /// </summary>
    private static Doc AfterOpenParen(
        ExpressionSyntax condition)
    {
        // The layouts made here without the expression visitors carry the comment the
        // condition owns after its last token themselves (OwnedTrailingComment), before `)`.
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
            // Pattern-bearing `is` conditions can chop (recursive pattern with ≥ 1
            // sub-property per spec § 4.3); the pattern's own chop machinery fires and
            // the parens' content sits at +1 indent so the chopped brace block lands at
            // +2 from the surrounding statement. The expression starts on the keyword's
            // line, one level out from that content, and an `and`/`or` continuation
            // goes one level deeper than its pattern's line: the content's level, where
            // a chopped condition's `&&`/`||` sits.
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
            // A typed list pattern (`value is int[] [1, 2, ..]`) — Roslyn parses the
            // element list as an array-rank specifier. Route through ExpressionVisitor
            // so the list portion chops; the parens sit at +1 so the bracket block
            // lands at +2 from the surrounding statement (Plan 4 Task 24g gap 3).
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
            // A negated condition (`!(...)`) can wrap an `is`-pattern whose internal
            // spacing NormalizeWhitespace mis-renders (`is >` -> `is>`). Route it
            // through ExpressionVisitor so the unary/parenthesized/pattern visitors
            // build each token's layout correctly.
            return new DocConcat(
                [
                    ExpressionVisitor
                        .Build(
                            condition),
                    new DocText(
                        ")"),
                ]);
        }

        // Any other condition stays on the keyword's line while the line fits, and otherwise
        // breaks where the visitors break it, as a negated one does (wrap to 80).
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

    /// <summary>
    /// The wrapper's opening text, the compound chopped exactly as a bare condition is, then
    /// the two closing parentheses, each after the comment its expression owns.
    /// </summary>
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
        // Compound &&/|| condition: first operand on the keyword line, each subsequent
        // operand starts a new hard line indented +1, with the operator at line start
        // (e.g. `&& b`, `|| c`). Spec § 4.3 chop_always — never flat, even for two
        // operands.
        var operands
            = FlattenCompound(
                condition);

        // The comment after an operand is printed here, at the end of its line (the next
        // operand starts a new one); the last operand's is the condition's own, printed by
        // the caller before `)` (CommentVisitor.OwnedTrailingComment).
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

            // A comment on its own line before the operator, or at the start of the operand
            // after it, goes above the operator's line as BinaryExpressionVisitor puts it.
            // Left out, the round-trip check refused the file (audit RF3, 2026-12-13).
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
        // Roslyn parses `a && b && c` left-associatively as `((a && b) && c)`, so we
        // walk the left spine collecting (operator, right-operand) pairs, then push
        // the deepest left-operand on top. We only descend through operators of the
        // SAME kind as the top — so `a && b || c` (which Roslyn parses as
        // `(a && b) || c`) chops at the OUTER `||` only, preserving the precedence
        // grouping visually. The first entry has no operator (null) —
        // the caller renders it without a leading operator.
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

    /// <summary>
    /// One operand of a chopped condition. A wrapping operand (a
    /// complex-argument call, a chopping chain) routes through the
    /// expression visitors — flat-island parity, ruled 2026-08-28: the
    /// operand slots of an already-chopped condition were flat text, so
    /// `&& Foo(a, b, c, d)` never chopped its arguments. A simple operand
    /// keeps the flat text render while its line fits
    /// (<see cref="FlatWhileItFits"/>).
    /// </summary>
    private static Doc BuildOperand(
        ExpressionSyntax operand)
    {
        if (IsLogicalSubGroup(operand))
        {
            // The sub-group stays inline to keep the precedence grouping visible; one holding
            // a comment is laid out by the binary visitor (a `//` comment inside its text
            // carried the source's line break and indentation: audit RF3c, 2026-12-16).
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

        // A one-operator comparison or sum (`x.Kind == Kind.Value`) stays on the operand's
        // line while it fits and otherwise wraps at its operator (plan family 3).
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

    /// <summary>
    /// True when the operand is itself a logical group (possibly
    /// parenthesized) — the flatten walk deliberately chops at the TOP
    /// operator only, so a lower-precedence sub-group (`a && b` inside
    /// `(a && b) || c`) stays inline to preserve the precedence grouping
    /// visually. The parity routing must not re-chop it.
    /// </summary>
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
    /// True for a condition chopped by its shape whatever the width: a compound
    /// <c>&amp;&amp;</c>/<c>||</c>, seen through a redundant pair of parentheses and through a
    /// negation's (<c>!(a &amp;&amp; b)</c>), the three forms <see cref="Build"/> chops. A
    /// <c>when</c> clause's condition is judged the same way (<see cref="WhenClauseLayout"/>).
    /// </summary>
    public static bool IsCompound(
        ExpressionSyntax condition)
        => IsCompoundLogical(
            condition)
            || TryUnwrapCompound(
                condition,
                out _,
                out _);

    /// <summary>
    /// True when <paramref name="condition"/> is a compound seen through a wrapper the chop
    /// keeps: a redundant pair of parentheses (<c>((a &amp;&amp; b))</c>) or a negation's
    /// (<c>!(a &amp;&amp; b)</c>, the #305 ruling of 2026-08-28). <paramref name="openText"/>
    /// is the wrapper's opening text and <paramref name="compound"/> the compound inside it.
    /// </summary>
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
