using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for <c>for</c>, <c>foreach</c>, <c>while</c> and <c>do</c>: Allman bodies
/// with <c>while (cond);</c> on its own line after a <c>do</c> body (spec § 5), compound
/// conditions chopped through <see cref="ConditionDoc"/> (spec § 3), and a <c>for</c> header
/// with one clause per line.
/// </summary>
/// <remarks>
/// A bare body reaches here only when it straddles a conditional directive
/// (<see cref="Rewriters.BareEmbeddedStatementBraceRewriter"/> braces every other one), and
/// <see cref="EmbeddedStatementDoc"/> renders it bare.
/// </remarks>
internal static class LoopStatementVisitor
{
    public static Doc Build(
        StatementSyntax loop)
        => loop switch
        {
            DoStatementSyntax @do => BuildDo(
                @do),
            ForEachStatementSyntax @foreach => BuildForEach(
                @foreach),
            ForEachVariableStatementSyntax @foreach =>
                ForEachVariableStatementVisitor
                    .Build(
                        @foreach),
            ForStatementSyntax @for => BuildFor(
                @for),
            WhileStatementSyntax @while => BuildWhile(
                @while),
            _ =>
                throw new ArgumentException(
                    $"LoopStatementVisitor does not handle {loop.GetType().Name}",
                    nameof(loop)),
        };

    private static DocConcat BuildDo(
        DoStatementSyntax @do)
        => new DocConcat(
            [
                new DocText(
                    "do"),
                BuildBracedBody(
                    @do.Statement),
                DocLine.Hard,
                new DocText(
                    "while "),
                ConditionDoc
                    .Build(
                        @do.OpenParenToken,
                        @do.Condition),
                new DocText(
                    ";"),
            ]);

    private static DocConcat BuildForEach(
        ForEachStatementSyntax @foreach)
    {
        // A wrapping collection goes through the expression visitors so it chops; the
        // flat-text path would render it to any width.
        if (ExpressionWrapping.Wraps(@foreach.Expression))
        {
            return new DocConcat(
                [
                    new DocText(
                        $"{ForEachHeaderPrefix(
                            @foreach)}"),
                    new DocIndent(
                        1,
                        ExpressionVisitor
                            .BuildBodyLevelInline(
                                @foreach.Expression)),
                    new DocText(
                        ")"),
                    BuildBracedBody(
                        @foreach.Statement)
                ]);
        }

        return new DocConcat(
            [
                FlatWhileItFits
                    .Build(
                        @foreach.Expression,
                        new DocConcat(
                            [
                                new DocText(
                                    ForEachHeaderText(
                                        @foreach)[..^1]),
                                CommentVisitor
                                    .OwnedTrailingComment(
                                        @foreach.Expression),
                                new DocText(
                                    ")"),
                            ]),
                        () =>
                            new DocConcat(
                                [
                                    new DocText(
                                        ForEachHeaderPrefix(
                                            @foreach)),
                                    new DocIndent(
                                        1,
                                        ExpressionVisitor
                                            .BuildBodyLevelInline(
                                                @foreach.Expression)),
                                    new DocText(
                                        ")")
                                ])),
                BuildBracedBody(
                    @foreach.Statement)
            ]);
    }

    private static string ForEachHeaderPrefix(
        ForEachStatementSyntax @foreach)
    {
        var await
            = @foreach
                .AwaitKeyword
                .IsKind(
                    SyntaxKind.AwaitKeyword)
                ? """await """
                : "";

        var type
            = @foreach
                .Type
                .WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString();

        return $"{await}foreach ({type} {@foreach
            .Identifier
            .Text} in ";
    }

    private static string ForEachHeaderText(
        ForEachStatementSyntax @foreach)
    {
        // Built from parts: cutting the normalized statement at the body's `{` would cut
        // inside a `{` the collection holds (an interpolated string's).
        var await
            = @foreach
                .AwaitKeyword
                .IsKind(
                    SyntaxKind.AwaitKeyword)
                ? """await """
                : "";

        var type
            = @foreach
                .Type
                .WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString();

        var identifier
            = @foreach
                .Identifier
                .Text;

        var collection
            = NormalizedText
                .SafeNormalizedText(
                    @foreach.Expression);

        return $"{await}foreach ({type} {identifier} in {collection})";
    }

    private static DocConcat BuildFor(
        ForStatementSyntax @for)
        => new DocConcat(
            [
                new DocText(
                    "for ("),
                new DocIndent(
                    1,
                    BuildForClauses(
                        @for)),
                new DocText(
                    ")"),
                BuildBracedBody(
                    @for.Statement),
            ]);

    private static DocConcat BuildForClauses(
        ForStatementSyntax @for)
        // The clauses take the layout of their statement forms; a multi-declarator,
        // multi-initializer or multi-incrementor clause has no structural owner and stays
        // flat text.
        => new DocConcat(
            [
                DocLine.Hard,
                ForInitializerDoc(
                    @for),
                new DocText(
                    ";"),
                DocLine.Hard,
                ForConditionDoc(
                    @for),
                new DocText(
                    ";"),
                DocLine.Hard,
                ForIncrementorDoc(
                    @for),
            ]);

    private static Doc ForInitializerDoc(
        ForStatementSyntax @for)
    {
        // A trivial initializer stays on one line (spec § 3).
        if (ForInitializerIsTrivial(@for))
        {
            return ForInitializerTextDoc(
                @for);
        }

        if (@for
                .Declaration is
            {
                Variables: [

                    {
                        Initializer: { } initializer
                    } declarator
                ]
            } declaration
            && declarator.ArgumentList is null)
        {
            var headerDeclaration
                = declaration
                    .WithVariables(
                        SyntaxFactory
                            .SingletonSeparatedList(
                                SyntaxFactory
                                    .VariableDeclarator(
                                        declarator.Identifier)));

            return EqualsClauseDoc
                .BuildClause(
                    initializer,
                    "=",
                    new DocText(
                        NormalizedText
                            .SafeFlatText(
                                headerDeclaration)));
        }

        if (@for.Declaration is null
            && @for.Initializers is [AssignmentExpressionSyntax assignment])
        {
            return AssignmentVisitor
                .BuildStatement(
                    assignment);
        }

        return ForInitializerTextDoc(
            @for);
    }

    /// <summary>
    /// True when the initializer's value is a trivial atom — a literal, an
    /// identifier, or a signed literal (<c>0</c>, <c>n</c>, <c>-1</c>) — for
    /// either the declaration or the expression-initializer form.
    /// </summary>
    private static bool ForInitializerIsTrivial(
        ForStatementSyntax @for)
    {
        var value
            = @for switch
            {

                {
                    Declaration.Variables: [

                        {
                            Initializer.Value: { } declared
                        }
                    ]
                } => declared,

                {
                    Declaration: null,
                    Initializers: [
                        AssignmentExpressionSyntax assigned
                    ]
                } =>
                    assigned
                        .Right,
                _ => null,
            };

        return value is LiteralExpressionSyntax
            or IdentifierNameSyntax
            or PrefixUnaryExpressionSyntax
            {
                Operand: LiteralExpressionSyntax
            };
    }

    private static DocConcat ForInitializerTextDoc(
        ForStatementSyntax @for)
    {
        var lastValue
            = @for
                .Declaration
                ?.Variables
                .LastOrDefault()
                ?.Initializer
                ?.Value
                ?? @for
                    .Initializers
                    .LastOrDefault();

        return new DocConcat(
            [
                new DocText(
                    ForInitializerText(
                        @for)),
                lastValue is null
                    ? DocEmpty.Instance
                    : CommentVisitor
                        .OwnedTrailingCommentOfText(
                            lastValue),
            ]);
    }

    private static string ForInitializerText(
        ForStatementSyntax @for)
    {
        if (@for
                .Declaration is { } declaration)
        {
            return ForClauseText(
                declaration);
        }

        return string
            .Join(
                ", ",
                @for
                    .Initializers
                    .Select(
                        ForClauseText));
    }

    private static Doc ForConditionDoc(
        ForStatementSyntax @for)
        => @for
            .Condition is { } condition
            ? ExpressionVisitor
                .BuildBodyLevelInline(
                    condition)
            : DocEmpty.Instance;

    private static Doc ForIncrementorDoc(
        ForStatementSyntax @for)
        => @for
            .Incrementors is [
            { } incrementor
        ]
            ? ExpressionVisitor
                .Build(
                    incrementor)
            : new DocConcat(
                [
                    new DocText(
                        ForIncrementorText(
                            @for)),
                    @for
                        .Incrementors
                        .LastOrDefault() is { } last
                        ? CommentVisitor
                            .OwnedTrailingCommentOfText(
                                last)
                        : DocEmpty.Instance,
                ]);

    private static string ForIncrementorText(
        ForStatementSyntax @for)
        => string
            .Join(
                ", ",
                @for
                    .Incrementors
                    .Select(
                        ForClauseText));

    private static string ForClauseText(
        SyntaxNode? clause)
        => clause is null
            ? ""
            : NormalizedText
                .SafeFlatText(
                    clause);

    private static DocConcat BuildWhile(
        WhileStatementSyntax @while)
        => new DocConcat(
            [
                new DocText(
                    "while "),
                ConditionDoc
                    .Build(
                        @while.OpenParenToken,
                        @while.Condition),
                BuildBracedBody(
                    @while.Statement),
            ]);

    /// <summary>
    /// A loop body; a bare one reaches here only when it straddles a conditional directive,
    /// and <see cref="EmbeddedStatementDoc"/> renders it bare.
    /// </summary>
    internal static Doc BuildBracedBody(
        StatementSyntax body)
        => EmbeddedStatementDoc
            .Build(
                body);

    /// <summary>
    /// True for the five loop statement kinds this visitor handles. Used by
    /// <see cref="BlockVisitor"/>'s dispatch and <c>IsBlockStatement</c> predicate
    /// (spec § 8 blank-line-before-block).
    /// </summary>
    public static bool IsLoop(
        StatementSyntax statement)
        => statement is DoStatementSyntax
            or ForEachStatementSyntax
            or ForEachVariableStatementSyntax
            or ForStatementSyntax
            or WhileStatementSyntax;
}
