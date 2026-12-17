using System.Diagnostics;
using Csf.Domain;
using Microsoft.CodeAnalysis;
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
    /// (<see cref="CommentVisitor.OwnedTrailingComment"/>). The expression starts a line
    /// of its own, so its continuation lines are one level in from it.
    /// </summary>
    public static Doc Build(
        ExpressionSyntax expression)
        => Build(
            expression,
            continuationIndent: 1);

    /// <param name="continuationIndent">
    /// The indent, in levels from the line the expression starts on, of its continuation
    /// lines: 1 where it starts a line of its own, 0 on a line already one level in
    /// (<see cref="BuildOnContinuationLine"/>).
    /// </param>
    internal static Doc Build(
        ExpressionSyntax expression,
        int continuationIndent)
        => WithOwnedTrailingComment(
            expression,
            BuildLayout(
                continuationIndent,
                expression));

    private static Doc WithOwnedTrailingComment(
        ExpressionSyntax expression,
        Doc layout)
        => CommentVisitor.OwnedTrailingComment(
            expression) is DocConcat comment
        ? new DocConcat(
            [
                layout,
                comment,
            ])
        : layout;

    // The layout with no owned comment, so the comment is added once. Only a chain, a
    // ternary and a pattern test have continuation lines of their own to place; every other
    // kind steps its parts from the line it starts on whatever the indent.
    private static Doc BuildLayout(
        int continuationIndent,
        ExpressionSyntax expression)
        => expression switch
        {
            AnonymousMethodExpressionSyntax anonymousMethod => AnonymousMethodVisitor.Build(
                anonymousMethod),
            AnonymousObjectCreationExpressionSyntax anonymousObject => AnonymousObjectVisitor.Build(
                anonymousObject),
            ArrayCreationExpressionSyntax arrayCreation => ArrayCreationVisitor.Build(
                arrayCreation),
            AssignmentExpressionSyntax assignment => AssignmentVisitor.Build(
                assignment),
            AwaitExpressionSyntax @await => AwaitVisitor.Build(
                @await),
            BaseExpressionSyntax @base => BaseExpressionVisitor.Build(
                @base),
            BaseObjectCreationExpressionSyntax creation => ObjectCreationVisitor.Build(
                creation),
            BinaryExpressionSyntax binary => BinaryExpressionVisitor.Build(
                binary,
                continuationIndent),
            CastExpressionSyntax cast => CastVisitor.Build(
                cast),
            CheckedExpressionSyntax @checked => CheckedExpressionVisitor.Build(
                @checked),
            CollectionExpressionSyntax collection => CollectionExpressionVisitor.Build(
                collection),
            ConditionalAccessExpressionSyntax conditionalAccess => ConditionalAccessVisitor.Build(
                conditionalAccess),
            ConditionalExpressionSyntax ternary => TernaryVisitor.Build(
                continuationIndent,
                ternary),
            DeclarationExpressionSyntax declaration => DeclarationExpressionVisitor.Build(
                declaration),
            ElementAccessExpressionSyntax elementAccess => ElementAccessVisitor.Build(
                elementAccess),
            ImplicitElementAccessSyntax implicitElementAccess => ElementAccessVisitor.BuildBrackets(
                implicitElementAccess.ArgumentList),
            IdentifierNameSyntax identifier => IdentifierVisitor.Build(
                identifier),
            ImplicitArrayCreationExpressionSyntax implicitArrayCreation => ArrayCreationVisitor.Build(
                implicitArrayCreation),
            ImplicitStackAllocArrayCreationExpressionSyntax implicitStackAlloc => ArrayCreationVisitor.Build(
                implicitStackAlloc),
            InitializerExpressionSyntax initializer => InitializerVisitor.Build(
                initializer),
            InterpolatedStringExpressionSyntax interpolatedString => InterpolatedStringVisitor.Build(
                interpolatedString),
            InvocationExpressionSyntax invocation => InvocationVisitor.Build(
                invocation),
            IsPatternExpressionSyntax isPattern => IsPatternExpressionVisitor.Build(
                continuationIndent,
                isPattern),
            LambdaExpressionSyntax lambda => LambdaVisitor.Build(
                lambda),
            LiteralExpressionSyntax literal => LiteralVisitor.Build(
                literal),
            MemberAccessExpressionSyntax memberAccess => MemberAccessVisitor.Build(
                memberAccess),
            ParenthesizedExpressionSyntax parenthesized => ParenthesizedExpressionVisitor.Build(
                parenthesized),
            PostfixUnaryExpressionSyntax postfix => UnaryExpressionVisitor.Build(
                postfix),
            PrefixUnaryExpressionSyntax prefix => UnaryExpressionVisitor.Build(
                prefix),
            QueryExpressionSyntax query => QueryExpressionVisitor.Build(
                query),
            RangeExpressionSyntax range => RangeExpressionVisitor.Build(
                range),
            // `ref` and `throw` have no visitor of their own: the keyword, then the operand
            // as it is laid out anywhere.
            RefExpressionSyntax @ref => new DocConcat(
                [
                    new DocText(
                        "ref "),
                    Build(
                        @ref.Expression),
                ]),
            StackAllocArrayCreationExpressionSyntax stackAlloc => ArrayCreationVisitor.Build(
                stackAlloc),
            SwitchExpressionSyntax @switch => SwitchExpressionVisitor.Build(
                @switch),
            ThisExpressionSyntax @this => ThisExpressionVisitor.Build(
                @this),
            ThrowExpressionSyntax @throw => new DocConcat(
                [
                    new DocText(
                        "throw "),
                    Build(
                        @throw.Expression),
                ]),
            TupleExpressionSyntax tuple => TupleExpressionVisitor.Build(
                tuple),
            WithExpressionSyntax with => WithExpressionVisitor.Build(
                with),
            _ => FlatText(
                expression),
        };

    // The kinds left to the fallback (a type name, `default`, `typeof`, `sizeof`, `field`,
    // an implicit element access) are one line each; a kind whose normalized text carries
    // the normalizer's line break would land its later lines at the renderer's current
    // indent, so such a kind needs a visitor of its own.
    private static DocText FlatText(
        ExpressionSyntax expression)
    {
        var text
            = NormalizedText.FlatText(
                expression);

        Debug.Assert(
            !text
                .Contains(
                    "\r\n"),
            $"{expression.Kind()} reaches the flat-text fallback with a line break");

        return new DocText(
            text);
    }

    /// <summary>
    /// <see cref="Build(ExpressionSyntax)"/> for an expression that starts on a line already
    /// one level in (a statement's <c>=</c> line, a member's <c>=&gt;</c> line, a header's
    /// parentheses): the operator lines of its chain, a ternary's <c>?</c>/<c>:</c> and a
    /// pattern's <c>and</c>/<c>or</c> share that line's level instead of stepping in again,
    /// while a part's own continuation still steps from the line it starts on (spec § 3).
    /// </summary>
    public static Doc BuildOnContinuationLine(
        ExpressionSyntax expression)
        => Build(
            expression,
            continuationIndent: 0);

    /// <summary>
    /// The value after a keyword that stays on the statement's line (<c>return</c>,
    /// <c>throw</c>, <c>yield return</c>) or a lambda's <c>=&gt;</c>: it starts on that line
    /// and lays out as anywhere, except that a collection expression with elements opens
    /// <c>[</c> on the next line one level in, as does one a pair or an <c>is</c> on that
    /// line opens (spec § 3).
    /// </summary>
    public static Doc BuildReturnValue(
        ExpressionSyntax value)
    {
        if (value is CollectionExpressionSyntax
            {
                Elements.Count: > 0,
            } collection)
        {
            return new DocIndent(
                1,
                CollectionExpressionVisitor.BuildBlock(
                    collection));
        }

        return CollectionExpressionVisitor.OpensBelowItsFirstLine(
            value)
            ? new DocIndent(
                1,
                Build(
                    value))
            : Build(
                value);
    }

    /// <summary>
    /// The value after an operator that opens a continuation line (<c>=</c>, <c>=&gt;</c>):
    /// on the operator's line it shares that line's level; pushed to a line of its own by a
    /// comment (<see cref="CommentVisitor.ValueStartsItsOwnLine"/>) it lays out as anywhere.
    /// A collection expression with elements opens <c>[</c> on the line below the operator
    /// at that line's level, as the pre-C# 12 array initializer opens its brace (spec § 3).
    /// </summary>
    public static Doc BuildValueAfter(
        SyntaxToken operatorToken,
        ExpressionSyntax value)
    {
        if (value is CollectionExpressionSyntax
            {
                Elements.Count: > 0,
            } collection)
        {
            return CollectionExpressionVisitor.BuildBlock(
                collection);
        }

        return CommentVisitor.ValueStartsItsOwnLine(
            operatorToken,
            value)
            ? Build(
                value)
            : BuildOnContinuationLine(
                value);
    }
}
