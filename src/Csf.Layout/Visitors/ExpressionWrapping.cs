using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The single unified wrapping predicate (Plan 4 / Task 24h). An expression wraps onto
/// multiple lines iff at least one of its chain links chops; anything that renders fully
/// inline does not wrap. Every visitor that owns a layout decision — the <c>=</c>
/// clause, the <c>=&gt;</c> expression body, a <c>return</c>, a switch-expression arm —
/// asks <see cref="Wraps"/> the one question, so the whole formatter agrees on what a
/// "wrapping" expression is.
/// </summary>
/// <remarks>
/// The rule, by expression kind:
/// <list type="bullet">
/// <item><b>Member-access / invocation chain</b> — wraps iff at least one <c>.</c>-link
///   chops under the per-link rule (<see cref="ChainChop"/> / <see cref="ReceiverClassifier"/>):
///   a link whose receiver is a value chops, a link whose receiver is a type stays
///   inline. <c>order.Name</c> wraps (instance receiver); <c>Guid.NewGuid()</c> does not
///   (type receiver); <c>Guid.NewGuid().ToString()</c> wraps (the <c>.ToString()</c>
///   link chops).</item>
/// <item><b>Binary expression</b> — a <c>&amp;&amp;</c> / <c>||</c> / <c>??</c> chain
///   ALWAYS wraps (chop-always parity with compound if/while conditions, #303); any
///   other binary wraps iff it has 2 or more operators. <c>a + b + c</c> wraps; a
///   single-operator arithmetic binary (<c>a + b</c>, <c>x * 2</c>) stays inline.</item>
/// <item><b>Conditional <c>?:</c></b> — always wraps (chops to three lines).</item>
/// <item><b>Switch expression</b> — always wraps (every arm on its own line).</item>
/// <item><b>Lambda</b> — wraps iff its body is a block or a wrapping expression by the rules
///   above, EXCEPT the small-lambda rule (#303, 2026-08-27): a body with exactly one
///   binary operator and both sides at most one property deep stays inline
///   (<c>x =&gt; x.A &amp;&amp; x.B</c>); more operators or a deeper operand wraps.</item>
/// <item>Every other kind stays inline.</item>
/// </list>
/// A <c>?.</c>-chain (<see cref="ConditionalAccessExpressionSyntax"/>) wraps under the
/// identical per-link rule as a <c>.</c>-chain (spec § 4.4; #303 ruling 2) — see
/// <see cref="ConditionalAccessVisitor.WouldChop"/>.
/// </remarks>
internal static class ExpressionWrapping
{
    /// <summary>
    /// The value-atom set (#305 ruling, 2026-08-28: "don't wrap if it's just
    /// a value or a value with one property accessor"): a literal, an
    /// identifier, `default`, a SINGLE accessor (`parameter.value`), a
    /// zero-argument 1-link static call (`Guid.NewGuid()`), or `nameof(x)`.
    /// Shared by argument position, object/array-initializer members and
    /// elements — the positions that keep an atom inline while everything
    /// deeper wraps.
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
            // An anonymous method is laid out by its visitor, never as flat text: the
            // normalized text of its block puts `delegate`, `{` and `}` on three lines
            // however short the body (audit L4, 2026-12-13).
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
    /// True when <paramref name="expression"/> is an invocation whose argument list
    /// carries an inline block-comment label (<c>/* checkOnly: */ false</c>), drilling
    /// through a single <c>await</c> wrapper (<c>await Foo(/* x: */ a)</c>). Such a call
    /// must chop one argument per line — see
    /// <see cref="ArgumentListVisitor.HasInlineCommentLabeledArguments"/> — so a flat-path
    /// context routes it into the chopper rather than the mangling flat renderer.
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
    /// The chop_always operator kinds: <c>&amp;&amp;</c> / <c>||</c> / <c>??</c> chains
    /// wrap from ONE operator, matching the compound if/while condition rule (which
    /// chops even at 2 clauses) — chop-always parity across every statement position
    /// (#303). Arithmetic / relational / bitwise binaries keep the 2-operator rule.
    /// </summary>
    private static bool IsAlwaysChoppedOperator(
        SyntaxKind syntaxKind)
        => syntaxKind is SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression
            or SyntaxKind.CoalesceExpression;

    /// <summary>
    /// True when any operand of the same-kind chain rooted at <paramref name="binary"/>
    /// carries a same-line trailing comment (<c>a // why</c>, <c>a /* mid */ + b</c>).
    /// The flat path cannot render such a comment — a line comment either swallows the
    /// rest of the expression or dangles it unindented, and a dropped comment
    /// round-trip-refuses the file (#280) — so a comment-bearing binary takes the
    /// wrapped path, whose per-operand splice (<see cref="BinaryExpressionVisitor"/>)
    /// preserves it. Mirrors the operand flattening the wrapped renderer uses.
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
    /// True when the member-access / invocation chain rooted at <paramref name="expression"/>
    /// chops at least one link. Defers to <see cref="ChainChop.TryBuild"/> — the same
    /// code that renders the chop — so the wrapping predicate can never disagree with
    /// the renderer about whether a chain breaks.
    /// </summary>
    private static bool ChainWraps(
        ExpressionSyntax expression)
        => ChainChop.TryBuild(expression) is not null;

    /// <summary>
    /// True when <paramref name="lambda"/>'s body forces the lambda onto multiple lines —
    /// a block body, or an expression body that itself wraps. A 1-call-chain /
    /// single-access / single-operator-binary / nested-lambda body keeps the lambda inline.
    /// </summary>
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
    /// Whether <paramref name="body"/> wraps when it is a lambda's expression body. A lambda
    /// body has a looser chain rule than the unified <see cref="Wraps"/>: a single 1-deep
    /// accessor / chain (<c>x =&gt; x.Id</c>, <c>x =&gt; x.ToList()</c>) reads fine on one
    /// line and stays inline, even though a standalone value-receiver link chops elsewhere.
    /// Only a 2+-link chain wraps; every other expression kind follows the unified rule.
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
    /// True when any argument's expression is structurally complex — an invocation
    /// that itself takes arguments, an object creation, a collection expression, or
    /// a block-bodied lambda (#305 ruling, 2026-08-28): such a list chops one
    /// argument per line even in a flat-preferring position (an <c>=</c> clause, a
    /// <c>return</c>), where a type-receiver call would otherwise render fully
    /// inline at any width. A list of simple arguments (identifiers, literals,
    /// shallow member access, argument-free calls) keeps the flat render.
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
                            // nameof(x) is an atom, not a call (#305
                            // ruling 2026-08-28) — never a complexity
                            // trigger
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
    /// The small-lambda body (#303, ruled 2026-08-27): exactly ONE binary operator
    /// whose two sides are each a shallow atom — an identifier, a literal, or a member
    /// access at most one property deep off an identifier / <c>this</c> receiver.
    /// <c>x =&gt; x.A &amp;&amp; x.B</c> stays inline — the statement-position
    /// chop-always parity deliberately does NOT reach inside a small lambda; more
    /// operators or a deeper operand (<c>x =&gt; x.Parent.Id == id</c>) wraps.
    /// </summary>
    private static bool IsSmallLambdaBinary(
        BinaryExpressionSyntax binary)
        => CountBinaryOperators(binary) == 1
            && IsShallowOperand(
                binary.Left)
            && IsShallowOperand(
                binary.Right);

    /// <summary>
    /// Counts the binary operators anywhere in <paramref name="expression"/>'s tree. A
    /// single-operator binary (<c>a + b</c>) returns 1; <c>a + b + c</c> and
    /// <c>a + b - c</c> both return 2.
    /// </summary>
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
