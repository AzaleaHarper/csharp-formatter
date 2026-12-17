using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Dispatches any <see cref="ExpressionSyntax"/> to its kind-specific visitor; a kind
/// with no visitor renders as flat normalized text. The one entry point for an expression
/// in any position (spec § 3): a statement, a value after <c>=</c> or <c>return</c>, an
/// operand, an argument, a header, a body, an arm's result all lay it out the same way.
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

    // The layout with no owned comment, so the comment is added once.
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
                    .Build(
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
            // `ref` and `throw` have no visitor of their own: the keyword, then the operand
            // as it is laid out anywhere.
            RefExpressionSyntax @ref =>
                new DocConcat(
                    [
                        new DocText(
                            "ref "),
                        Build(
                            @ref.Expression),
                    ]),
            SwitchExpressionSyntax @switch =>
                SwitchExpressionVisitor
                    .Build(
                        @switch),
            ThisExpressionSyntax @this =>
                ThisExpressionVisitor
                    .Build(
                        @this),
            ThrowExpressionSyntax @throw =>
                new DocConcat(
                    [
                        new DocText(
                            "throw "),
                        Build(
                            @throw.Expression),
                    ]),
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
