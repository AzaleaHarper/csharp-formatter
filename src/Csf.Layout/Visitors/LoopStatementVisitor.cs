using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for <c>for</c>, <c>foreach</c>, <c>while</c> and <c>do</c>: Allman bodies
/// with <c>while (cond);</c> on its own line after a <c>do</c> body (spec § 5), header
/// expressions laid out through <see cref="ConditionDoc"/> (spec § 3), and a <c>for</c> header
/// with one clause per line, <c>for (;;)</c> apart.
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
            ForEachVariableStatementSyntax @foreach => ForEachVariableStatementVisitor.Build(
                @foreach),
            ForStatementSyntax @for => BuildFor(
                @for),
            WhileStatementSyntax @while => BuildWhile(
                @while),
            _ => throw new ArgumentException(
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
                ConditionDoc.Build(
                    @do.OpenParenToken,
                    @do.Condition),
                new DocText(
                    ";"),
            ]);

    // The source after `in` lays out as any header expression does (spec § 3); the loop
    // variable stays on the keyword's line.
    private static DocConcat BuildForEach(
        ForEachStatementSyntax @foreach)
        => new DocConcat(
            [
                new DocText(
                    ForEachHeaderPrefix(
                        @foreach)),
                ConditionDoc.Content(
                    @foreach.Expression),
                new DocText(
                    ")"),
                BuildBracedBody(
                    @foreach.Statement),
            ]);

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

    private static DocConcat BuildFor(
        ForStatementSyntax @for)
        => new DocConcat(
            [
                ForHeaderDoc(
                    @for),
                BuildBracedBody(
                    @for.Statement),
            ]);

    // `for (;;)` has no clause to give a line to (spec § 3). The clauses hug `for (` as a
    // tuple's items do, the first beside it and the others lined up under it; past 80 columns,
    // where the old form fits, and after a comment on the `(`, `for (` ends its line instead.
    private static Doc ForHeaderDoc(
        ForStatementSyntax @for)
    {
        if (HasNoClause(
            @for))
        {
            return new DocText(
                "for (;;)");
        }

        var openParenComments
            = CommentVisitor.BuildTrailing(
                @for.OpenParenToken);

        DocConcat chopped
            = new(
                [
                    new DocText(
                        "for ("),
                    openParenComments,
                    new DocIndent(
                        1,
                        BuildForClauses(
                            @for: @for,
                            firstOnOpenLine: false)),
                    new DocText(
                        ")"),
                ]);

        if (openParenComments is not DocEmpty)
        {
            return chopped;
        }

        return new DocFirstFit(
            Preferred: new DocConcat(
                [
                    new DocText(
                        "for ("),
                    new DocAlign(
                        new DocConcat(
                            [
                                BuildForClauses(
                                    @for: @for,
                                    firstOnOpenLine: true),
                                new DocText(
                                    ")"),
                            ])),
                ]),
            Fallback: chopped);
    }

    private static bool HasNoClause(
        ForStatementSyntax @for)
        => @for.Declaration is null
        && @for
            .Initializers
            .Count
            == 0
        && @for.Condition is null
        && @for
            .Incrementors
            .Count
            == 0;

    // An empty clause is a bare `;` line, except an empty incrementor clause, which would be
    // a line of nothing but the caller's `)`: that `)` hugs the condition instead (spec § 3).
    // A comment after a `;` stays after it; after the last `;` a `//` one sends `)` down.
    private static DocConcat BuildForClauses(
        bool firstOnOpenLine,
        ForStatementSyntax @for)
        => new DocConcat(
            [
                firstOnOpenLine
                    ? DocEmpty.Instance
                    : DocLine.Hard,
                ForInitializerDoc(
                    @for),
                new DocText(
                    ";"),
                CommentVisitor.BuildTrailing(
                    @for.FirstSemicolonToken),
                DocLine.Hard,
                ForConditionDoc(
                    @for),
                new DocText(
                    ";"),
                @for
                    .Incrementors
                    .Count
                    == 0
                    ? CommentVisitor.TrailingCommentsBeforeCloser(
                        @for.SecondSemicolonToken)
                    : new DocConcat(
                        [
                            CommentVisitor.BuildTrailing(
                                @for.SecondSemicolonToken),
                            DocLine.Hard,
                            ClauseListDoc(
                                @for.Incrementors,
                                ExpressionVisitor.Build),
                        ]),
            ]);

    private static Doc ForInitializerDoc(
        ForStatementSyntax @for)
        => @for.Declaration is { } declaration
        ? HeaderDeclarationDoc.Build(
            declaration)
        : ClauseListDoc(
            @for.Initializers,
            ForInitializerExpressionDoc);

    /// <summary>
    /// The expressions of one <c>for</c> clause: the first on the clause's line, every later
    /// one on a line of its own at that same level (spec § 3). A comment between the items
    /// has no place in that form, so the clause keeps its text (exception 7).
    /// </summary>
    private static Doc ClauseListDoc(
        SeparatedSyntaxList<ExpressionSyntax> items,
        Func<ExpressionSyntax, Doc> build)
    {
        if (items.Count == 0)
        {
            return DocEmpty.Instance;
        }

        if (!HasNothingButWhitespaceBetween(
            items))
        {
            return new DocConcat(
                [
                    new DocText(
                        ClauseTextWithComments(
                            items)),
                    CommentVisitor.OwnedTrailingCommentOfText(
                        items.Last()),
                ]);
        }

        if (items.Count == 1)
        {
            return build(
                items[0]);
        }

        List<Doc> docs
            = new(
                items.Count * 3);

        docs
            .Add(
                build(
                    items[0]));

        for (var index = 1;
             index < items.Count;
             index++)
        {
            docs
                .Add(
                    new DocText(
                        ","));

            docs
                .Add(
                    DocLine.Hard);

            docs
                .Add(
                    build(
                        items[index]));
        }

        return new DocConcat(
            docs);
    }

    // The trivia the items' own layouts do not place: around each separator and on the
    // outer edges of every item but the clause's first and last token.
    private static bool HasNothingButWhitespaceBetween(
        SeparatedSyntaxList<ExpressionSyntax> items)
    {
        for (var index = 0;
             index < items.Count;
             index++)
        {
            if (index > 0
                && CommentVisitor.HasLeadingCommentOrDirective(
                    items[index])
                || index
                    < items.Count - 1
                    && CommentVisitor.HasTrailingComment(
                        items[index]))
            {
                return false;
            }
        }

        foreach (var separator in items.GetSeparators())
        {
            if (CommentVisitor.HasLeadingCommentOrDirective(
                separator)
                || CommentVisitor.HasTrailingComment(
                    separator))
            {
                return false;
            }
        }

        return true;
    }

    // The list has no node of its own to normalize, so it is normalized as an argument list
    // and unwrapped; the last item's trailing trivia is left to OwnedTrailingCommentOfText,
    // whose line break keeps a `//` comment from swallowing the `;` or `)` that follows.
    private static string ClauseTextWithComments(
        SeparatedSyntaxList<ExpressionSyntax> items)
    {
        var last
            = items.Last();

        var asArguments
            = SyntaxFactory.ArgumentList(
                SyntaxFactory.SeparatedList<ArgumentSyntax>(
                    items
                        .GetWithSeparators()
                        .Select(
                            nodeOrToken => nodeOrToken.AsNode() is ExpressionSyntax item
                                ? SyntaxFactory.Argument(
                                    item == last
                                        ? item.WithoutTrailingTrivia()
                                        : item)
                                : nodeOrToken)));

        return NormalizedText.SafeFlatText(
            asArguments)[1..^1]
            .Trim();
    }

    private static Doc ForInitializerExpressionDoc(
        ExpressionSyntax initializer)
        => initializer is AssignmentExpressionSyntax assignment
        ? HeaderDeclarationDoc.Assignment(
            assignment)
        : ExpressionVisitor.Build(
            initializer);

    private static Doc ForConditionDoc(
        ForStatementSyntax @for)
        => @for.Condition is { } condition
        ? ExpressionVisitor.Build(
            condition)
        : DocEmpty.Instance;

    private static DocConcat BuildWhile(
        WhileStatementSyntax @while)
        => new DocConcat(
            [
                new DocText(
                    "while "),
                ConditionDoc.Build(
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
        => EmbeddedStatementDoc.Build(
            body);

    /// <summary>
    /// True for the statements this visitor builds; <see cref="BlockVisitor"/> also counts
    /// them as block statements, which take a blank line before them (spec § 8).
    /// </summary>
    public static bool IsLoop(
        StatementSyntax statement)
        => statement is DoStatementSyntax
        or ForEachStatementSyntax
        or ForEachVariableStatementSyntax
        or ForStatementSyntax
        or WhileStatementSyntax;
}
