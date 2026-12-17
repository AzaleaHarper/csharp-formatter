using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Dispatches any <see cref="ExpressionSyntax"/> to its kind-specific visitor; a kind
/// with no visitor renders as flat normalized text.
/// </summary>
internal static class ExpressionVisitor
{
    /// <summary>
    /// Builds the Doc IR for <paramref name="expression"/> by its kind, followed by the
    /// same-line comment after its last token when the expression owns it
    /// (<see cref="CommentVisitor.OwnedTrailingComment"/>).
    /// </summary>
    public static Doc Build(
        ExpressionSyntax expression)
        => WithOwnedTrailingComment(
            expression,
            BuildLayout(
                expression));

    /// <summary>
    /// Builds an expression that is the whole expression of a statement or body (a
    /// <c>return</c> operand, a switch-arm result): a binary expression with two or more
    /// operators wraps with the operator at line start; every other kind renders as
    /// <see cref="Build"/> does.
    /// </summary>
    public static Doc BuildBodyLevel(
        ExpressionSyntax expression)
        => WithOwnedTrailingComment(expression, expression switch
        {
            BinaryExpressionSyntax binary when ExpressionWrapping.Wraps(binary) => BinaryExpressionVisitor.Build(binary),
            _ => BuildLayout(expression),
        });

    /// <summary>
    /// Builds a body-level expression whose keyword (<c>=&gt; </c>, <c>= </c>,
    /// <c>return </c>) precedes it on the same line: a wrapping binary expression keeps
    /// its first operand on the keyword's line and wraps the later operators below, one
    /// level in; every other kind renders as <see cref="Build"/> does.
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
            // The chop sees through parentheses and `!`: `return (!a || b);` chops the
            // inner compound inside the kept wrapper. Layout only; the parentheses are
            // not rewritten here.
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
            // `ref` and `throw` have no visitor of their own: flat while the line fits,
            // otherwise broken where the operand's visitor breaks.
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
