using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Top-level dispatcher for any <see cref="ExpressionSyntax"/>. Pattern-matches on the
/// concrete expression kind and delegates to the matching kind-specific visitor; falls
/// back to <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> for kinds that have
/// no dedicated visitor yet.
/// </summary>
/// <remarks>
/// The arms, by family: the atomic and access expressions (identifier, literal,
/// <c>this</c>, <c>base</c>, parenthesized, member access, element access, conditional
/// access); the operators (binary, unary prefix/postfix, ternary, assignment, cast,
/// <c>ref</c>, <c>throw</c>); invocation (with chain-chop), lambda and anonymous method,
/// object / array / anonymous-object creation, initializer, <c>with</c> and collection
/// expressions; is-pattern, switch-expression, tuple and declaration expressions
/// (<c>var (a, b)</c> deconstruction); interpolated strings (recursive into the
/// <c>{expr}</c> holes), range expressions (tight <c>..</c>), <c>await</c>, and
/// <c>checked</c>/<c>unchecked</c>. Raw string literals (<c>"""..."""</c>) flow through
/// the <see cref="LiteralVisitor"/> arm, which preserves <c>Token.Text</c> verbatim. The
/// fallback arm preserves behavior for any kind that still has no dedicated visitor —
/// every expression still renders, just without kind-specific layout.
///
/// Callers that only need flat text still read it via <c>NormalizeWhitespace</c>
/// directly; the statement and member visitors (<see cref="JumpStatementVisitor"/>,
/// <see cref="LocalDeclarationVisitor"/>, <see cref="BlockVisitor"/>'s
/// expression-statement arm, the attribute argument list path in
/// <see cref="AttributeVisitor"/>) route their expressions through <see cref="Build"/>
/// so kind-specific layout — the spec § 4.3 ternary-chop shape
/// (<c>return cond\n    ? a\n    : b;</c>), argument-list chops, initializer blocks —
/// fires end-to-end.
/// </remarks>
internal static class ExpressionVisitor
{
    /// <summary>
    /// Builds Doc IR for <paramref name="expression"/> by its kind, ending with the same-line
    /// comment after its last token when the expression owns it
    /// (<see cref="CommentVisitor.OwnedTrailingComment"/>), as every entry here does.
    /// </summary>
    public static Doc Build(
        ExpressionSyntax expression)
        => WithOwnedTrailingComment(
            expression,
            BuildLayout(
                expression));

    /// <summary>
    /// Builds Doc IR for an expression that is the WHOLE expression of a statement or
    /// body — a <c>return</c> operand, a switch-arm result, etc. A
    /// binary expression wraps (operator at line start) only when it has 2+ operators;
    /// a single-operator binary renders inline. Every other kind routes through
    /// <see cref="Build"/> unchanged.
    /// </summary>
    public static Doc BuildBodyLevel(
        ExpressionSyntax expression)
        => WithOwnedTrailingComment(expression, expression switch
        {
            BinaryExpressionSyntax binary when ExpressionWrapping.Wraps(binary) => BinaryExpressionVisitor.Build(binary),
            _ => BuildLayout(expression),
        });

    /// <summary>
    /// Builds Doc IR for a body-level expression whose keyword (<c>=&gt; </c>,
    /// <c>= </c>, <c>return </c>) is emitted INLINE before it. A
    /// binary expression with 2+ operators keeps its first operand on the keyword's line
    /// and wraps only the 2nd-and-later operators below, each continuation line at a flat
    /// one-level (+4) indent; a single-operator binary renders fully inline. Every other
    /// kind routes through <see cref="Build"/> unchanged — it already renders inline-first.
    /// </summary>
    public static Doc BuildBodyLevelInline(
        ExpressionSyntax expression)
        => WithOwnedTrailingComment(
            expression,
            BuildBodyLevelInlineLayout(
                expression));

    private static Doc WithOwnedTrailingComment(
        ExpressionSyntax expression,
        Doc layout)
        => CommentVisitor
            .OwnedTrailingComment(
                expression) is DocConcat comment
            ? new DocConcat(
                [
                    layout,
                    comment,
                ])
            : layout;

    private static Doc BuildBodyLevelInlineLayout(
        ExpressionSyntax expression)
        => expression switch
        {
            BinaryExpressionSyntax binary
                when ExpressionWrapping.Wraps(binary) =>
                    BinaryExpressionVisitor
                        .BuildBodyLevelInline(
                            binary),
            // chop-always sees through parens and `!` (#305 ruling, 2026-08-28):
            // `return (!a || b);` / `x = !(a && b);` chop the inner compound with
            // the wrapper preserved — layout only, the parens are never rewritten
            // away.
            ParenthesizedExpressionSyntax parenthesized
                when ExpressionWrapping.Wraps(parenthesized.Expression) =>
                    new DocConcat(
                        [
                            new DocText(
                                "("),
                            BuildBodyLevelInline(
                                parenthesized.Expression),
                            new DocText(
                                ")"),
                        ]),
            PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.LogicalNotExpression
            } logicalNot when ExpressionWrapping.Wraps(logicalNot.Operand) =>
                new DocConcat(
                    [
                        new DocText(
                            "!"),
                        BuildBodyLevelInline(
                            logicalNot.Operand),
                    ]),
            _ => BuildLayout(
                expression),
        };

    // The layout of each entry with no owned comment: an entry that falls back to another's
    // layout calls this, so the comment is added once.
    private static Doc BuildLayout(
        ExpressionSyntax expression)
        => expression switch
        {
            AnonymousMethodExpressionSyntax anonymousMethod =>
                AnonymousMethodVisitor
                    .Build(
                        anonymousMethod),
            AnonymousObjectCreationExpressionSyntax anonymousObject =>
                AnonymousObjectVisitor
                    .Build(
                        anonymousObject),
            ArrayCreationExpressionSyntax arrayCreation =>
                ArrayCreationVisitor
                    .Build(
                        arrayCreation),
            AssignmentExpressionSyntax assignment =>
                AssignmentVisitor
                    .Build(
                        assignment),
            AwaitExpressionSyntax @await =>
                AwaitVisitor
                    .Build(
                        @await),
            BaseExpressionSyntax @base =>
                BaseExpressionVisitor
                    .Build(
                        @base),
            BaseObjectCreationExpressionSyntax creation =>
                ObjectCreationVisitor
                    .Build(
                        creation),
            BinaryExpressionSyntax binary =>
                BinaryExpressionVisitor
                    .BuildInline(
                        binary),
            CastExpressionSyntax cast =>
                CastVisitor
                    .Build(
                        cast),
            CheckedExpressionSyntax @checked =>
                CheckedExpressionVisitor
                    .Build(
                        @checked),
            CollectionExpressionSyntax collection =>
                CollectionExpressionVisitor
                    .Build(
                        collection),
            ConditionalAccessExpressionSyntax conditionalAccess =>
                ConditionalAccessVisitor
                    .Build(
                        conditionalAccess),
            ConditionalExpressionSyntax ternary =>
                TernaryVisitor
                    .Build(
                        ternary),
            DeclarationExpressionSyntax declaration =>
                DeclarationExpressionVisitor
                    .Build(
                        declaration),
            ElementAccessExpressionSyntax elementAccess =>
                ElementAccessVisitor
                    .Build(
                        elementAccess),
            IdentifierNameSyntax identifier =>
                IdentifierVisitor
                    .Build(
                        identifier),
            ImplicitArrayCreationExpressionSyntax implicitArrayCreation =>
                ArrayCreationVisitor
                    .Build(
                        implicitArrayCreation),
            InitializerExpressionSyntax initializer =>
                InitializerVisitor
                    .Build(
                        initializer),
            InterpolatedStringExpressionSyntax interpolatedString =>
                InterpolatedStringVisitor
                    .Build(
                        interpolatedString),
            InvocationExpressionSyntax invocation =>
                InvocationVisitor
                    .Build(
                        invocation),
            IsPatternExpressionSyntax isPattern =>
                IsPatternExpressionVisitor
                    .Build(
                        isPattern),
            LambdaExpressionSyntax lambda =>
                LambdaVisitor
                    .Build(
                        lambda),
            LiteralExpressionSyntax literal =>
                LiteralVisitor
                    .Build(
                        literal),
            MemberAccessExpressionSyntax memberAccess =>
                MemberAccessVisitor
                    .Build(
                        memberAccess),
            ParenthesizedExpressionSyntax parenthesized =>
                ParenthesizedExpressionVisitor
                    .Build(
                        parenthesized),
            PostfixUnaryExpressionSyntax postfix =>
                UnaryExpressionVisitor
                    .Build(
                        postfix),
            PrefixUnaryExpressionSyntax prefix =>
                UnaryExpressionVisitor
                    .Build(
                        prefix),
            RangeExpressionSyntax range =>
                RangeExpressionVisitor
                    .Build(
                        range),
            // A `ref` or `throw` expression stays on one line while the line fits, as every
            // expression this switch does not route does at any width, and otherwise breaks
            // where the visitors break its operand (wrap to 80).
            RefExpressionSyntax @ref =>
                FlatWhileItFits
                    .Build(
                        @ref,
                        FlatText(
                            @ref),
                        () =>
                            new DocConcat(
                                [
                                    new DocText(
                                        "ref "),
                                    Build(
                                        @ref.Expression)
                                ])),
            SwitchExpressionSyntax @switch =>
                SwitchExpressionVisitor
                    .Build(
                        @switch),
            ThisExpressionSyntax @this =>
                ThisExpressionVisitor
                    .Build(
                        @this),
            ThrowExpressionSyntax @throw =>
                FlatWhileItFits
                    .Build(
                        @throw,
                        FlatText(
                            @throw),
                        () =>
                            new DocConcat(
                                [
                                    new DocText(
                                        "throw "),
                                    BuildBodyLevelInline(
                                        @throw.Expression)
                                ])),
            TupleExpressionSyntax tuple =>
                TupleExpressionVisitor
                    .Build(
                        tuple),
            WithExpressionSyntax with =>
                WithExpressionVisitor
                    .Build(
                        with),
            _ => FlatText(
                expression),
        };

    private static DocText FlatText(
        ExpressionSyntax expression)
        => new(
            NormalizedText
                .FlatText(
                    expression));
}
