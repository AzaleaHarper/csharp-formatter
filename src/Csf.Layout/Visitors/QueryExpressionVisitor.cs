using System.Runtime.InteropServices;
using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a query expression csf keeps (spec § 12 rewrites the simple ones
/// into method calls): <c>from</c> stays on the line the query starts on and every later
/// clause starts a line of its own one level in, an <c>into</c> continuation's clauses at
/// that same level after the <c>group</c> or <c>select</c> line that carries the
/// <c>into</c>. Each clause value goes through
/// <see cref="ExpressionVisitor.Build(ExpressionSyntax)"/>, so a call, a chain or an
/// initializer inside a clause lays out as it does anywhere (spec § 3). A comment after a
/// clause stays on the clause's line and a comment on a line of its own between clauses
/// keeps its line at the clauses' level.
/// </summary>
internal static class QueryExpressionVisitor
{
    public static Doc Build(
        QueryExpressionSyntax query)
    {
        // A comment inside a clause but outside its values (`join l in lines /* c */ on`)
        // has no place in the rebuilt form (spec § 3, exception 7); one between clauses or
        // after a clause is placed by BuildBody, one inside a value by the value's own
        // layout.
        if (SemanticContext.InFlatInterpolationHole
            || !ClausesCanRebuild(
                query))
        {
            return new DocText(
                NormalizedText.SafeFlatText(
                    query));
        }

        return new DocConcat(
            [
                BuildFrom(
                    query.FromClause),
                CommentVisitor.BuildTrailing(
                    query.FromClause),
                new DocIndent(
                    1,
                    BuildBody(
                        query.Body)),
            ]);
    }

    private static bool ClausesCanRebuild(
        QueryExpressionSyntax query)
    {
        List<SyntaxNode> values
            = new();

        if (!ClauseCanRebuild(
            query.FromClause,
            values))
        {
            return false;
        }

        for (
            var body = query.Body;
            body is not null;
            body
                = body.Continuation?.Body)
        {
            foreach (var clause in body.Clauses)
            {
                if (!ClauseCanRebuild(
                    clause,
                    values))
                {
                    return false;
                }
            }

            if (!ClauseCanRebuild(
                body.SelectOrGroup,
                values)
                || body.Continuation is { } continuation
                    && !ContinuationCanRebuild(
                        body.SelectOrGroup,
                        continuation))
            {
                return false;
            }
        }

        return true;
    }

    // The clause's own first and last tokens' outer trivia are the comments BuildBody
    // places; a directive or disabled text above a clause has no line of its own there.
    private static bool ClauseCanRebuild(
        SyntaxNode clause,
        List<SyntaxNode> values)
    {
        values.Clear();

        AddClauseValues(
            clause,
            values);

        return !HasDirectiveOrDisabledText(
            clause
                .GetFirstToken()
                .LeadingTrivia)
            && CommentVisitor.HasNothingButWhitespaceInside(
                clause,
                CollectionsMarshal.AsSpan(
                    values));
    }

    // Every value of one clause: each lays out through its own visitor, which places the
    // comments inside it.
    private static void AddClauseValues(
        SyntaxNode clause,
        List<SyntaxNode> values)
    {
        switch (clause)
        {
            case FromClauseSyntax fromClause:
            {
                values
                    .Add(
                        fromClause.Expression);

                break;
            }
            case LetClauseSyntax letClause:
            {
                values
                    .Add(
                        letClause.Expression);

                break;
            }
            case JoinClauseSyntax joinClause:
            {
                values
                    .Add(
                        joinClause.InExpression);

                values
                    .Add(
                        joinClause.LeftExpression);

                values
                    .Add(
                        joinClause.RightExpression);

                break;
            }
            case WhereClauseSyntax whereClause:
            {
                values
                    .Add(
                        whereClause.Condition);

                break;
            }
            case OrderByClauseSyntax orderByClause:
            {
                foreach (var ordering in orderByClause.Orderings)
                {
                    values
                        .Add(
                            ordering.Expression);
                }

                break;
            }
            case SelectClauseSyntax selectClause:
            {
                values
                    .Add(
                        selectClause.Expression);

                break;
            }
            case GroupClauseSyntax groupClause:
            {
                values
                    .Add(
                        groupClause.GroupExpression);

                values
                    .Add(
                        groupClause.ByExpression);

                break;
            }
        }
    }

    private static bool HasDirectiveOrDisabledText(
        SyntaxTriviaList triviaList)
        => triviaList
            .Any(
                static trivia => trivia.IsDirective
                    || trivia
                        .IsKind(
                            SyntaxKind.DisabledTextTrivia));

    // `into g` shares the select or group line, so a comment between that clause and `into`,
    // or around `into` itself, has no place; one after `g` is placed on that line.
    private static bool ContinuationCanRebuild(
        SelectOrGroupClauseSyntax selectOrGroup,
        QueryContinuationSyntax continuation)
        => !CommentVisitor.HasTrailingComment(
            selectOrGroup)
        && CommentVisitor.OnlyWhitespace(
            continuation
                .IntoKeyword
                .LeadingTrivia)
        && CommentVisitor.OnlyWhitespace(
            continuation
                .IntoKeyword
                .TrailingTrivia)
        && CommentVisitor.OnlyWhitespace(
            continuation
                .Identifier
                .LeadingTrivia);

    // The last clause's trailing comment is the query's outer trivia, which whatever holds
    // the query places.
    private static DocConcat BuildBody(
        QueryBodySyntax body)
    {
        List<Doc> docList
            = new(
                body
                    .Clauses
                    .Count
                    * 4
                    + 6);

        foreach (var clause in body.Clauses)
        {
            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    CommentVisitor.BuildLeading(
                        clause));

            docList
                .Add(
                    BuildClause(
                        clause));

            docList
                .Add(
                    CommentVisitor.BuildTrailing(
                        clause));
        }

        docList
            .Add(
                DocLine.Hard);

        docList
            .Add(
                CommentVisitor.BuildLeading(
                    body.SelectOrGroup));

        docList
            .Add(
                BuildSelectOrGroup(
                    body.SelectOrGroup));

        if (body.Continuation is { } continuation)
        {
            docList
                .Add(
                    new DocText(
                        $" into {continuation
                            .Identifier
                            .IdentifierText()}"));

            docList
                .Add(
                    CommentVisitor.BuildTrailing(
                        continuation.Identifier));

            docList
                .Add(
                    BuildBody(
                        continuation.Body));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildClause(
        QueryClauseSyntax clause)
        => clause switch
        {
            FromClauseSyntax fromClause => BuildFrom(
                fromClause),
            LetClauseSyntax letClause => new DocConcat(
                [
                    new DocText(
                        $"let {letClause
                            .Identifier
                            .IdentifierText()} = "),
                    ExpressionVisitor.Build(
                        letClause.Expression),
                ]),
            JoinClauseSyntax joinClause => BuildJoin(
                joinClause),
            WhereClauseSyntax whereClause => new DocConcat(
                [
                    new DocText(
                        "where "),
                    ExpressionVisitor.Build(
                        whereClause.Condition),
                ]),
            OrderByClauseSyntax orderByClause => BuildOrderBy(
                orderByClause),
            _ => throw new ArgumentException(
                $"QueryExpressionVisitor does not handle {clause
                    .GetType()
                    .Name}",
                nameof(clause)),
        };

    private static DocConcat BuildFrom(
        FromClauseSyntax fromClause)
        => new DocConcat(
            [
                new DocText(
                    $"from {RangeVariable(
                        fromClause.Type,
                        fromClause.Identifier)} in "),
                ExpressionVisitor.Build(
                    fromClause.Expression),
            ]);

    private static DocConcat BuildJoin(
        JoinClauseSyntax joinClause)
        => new DocConcat(
            [
                new DocText(
                    $"join {RangeVariable(
                        joinClause.Type,
                        joinClause.Identifier)} in "),
                ExpressionVisitor.Build(
                    joinClause.InExpression),
                new DocText(
                    " on "),
                ExpressionVisitor.Build(
                    joinClause.LeftExpression),
                new DocText(
                    " equals "),
                ExpressionVisitor.Build(
                    joinClause.RightExpression),
                new DocText(
                    joinClause.Into is { } intoClause
                        ? $" into {intoClause
                            .Identifier
                            .IdentifierText()}"
                        : ""),
            ]);

    private static string RangeVariable(
        TypeSyntax? type,
        SyntaxToken identifier)
        => type is null
        ? identifier.IdentifierText()
        : $"{NormalizedText.FlatText(
            type)} {identifier.IdentifierText()}";

    // The first key on the clause's line, every later one on a line of its own one level
    // in: the clause is a construct of several parts (spec § 3).
    private static DocConcat BuildOrderBy(
        OrderByClauseSyntax orderByClause)
    {
        var orderings
            = orderByClause.Orderings;

        List<Doc> docList
            = new(
                orderings.Count * 3);

        docList
            .Add(
                new DocText(
                    "orderby "));

        for (
            var index = 0;
            index < orderings.Count;
            index++)
        {
            if (index > 0)
            {
                docList
                    .Add(
                        new DocText(
                            ","));

                docList
                    .Add(
                        new DocIndent(
                            1,
                            DocLine.Hard));
            }

            docList
                .Add(
                    BuildOrdering(
                        orderings[index]));
        }

        return new DocConcat(
            docList);
    }

    private static Doc BuildOrdering(
        OrderingSyntax ordering)
    {
        var direction
            = ordering.AscendingOrDescendingKeyword;

        var doc
            = ExpressionVisitor.Build(
                ordering.Expression);

        if (direction.RawKind == 0)
        {
            return doc;
        }

        return new DocConcat(
            [
                doc,
                new DocText(
                    $" {direction.Text}"),
            ]);
    }

    private static DocConcat BuildSelectOrGroup(
        SelectOrGroupClauseSyntax selectOrGroup)
        => selectOrGroup switch
        {
            SelectClauseSyntax selectClause => new DocConcat(
                [
                    new DocText(
                        "select "),
                    ExpressionVisitor.Build(
                        selectClause.Expression),
                ]),
            GroupClauseSyntax groupClause => new DocConcat(
                [
                    new DocText(
                        "group "),
                    ExpressionVisitor.Build(
                        groupClause.GroupExpression),
                    new DocText(
                        " by "),
                    ExpressionVisitor.Build(
                        groupClause.ByExpression),
                ]),
            _ => throw new ArgumentException(
                $"QueryExpressionVisitor does not handle {selectOrGroup
                    .GetType()
                    .Name}",
                nameof(selectOrGroup)),
        };
}
