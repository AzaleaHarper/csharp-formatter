using System.Runtime.InteropServices;
using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a query expression csf keeps (spec § 12 rewrites the simple ones
/// into method calls): <c>from</c> stays on the line the query starts on, every later clause
/// starts a line of its own one level in, and an <c>into</c> continuation's clauses sit one
/// level in from the <c>group</c> or <c>select</c> line that carries the <c>into</c>. Each
/// clause value goes through <see cref="ExpressionVisitor.Build(ExpressionSyntax)"/>, so a
/// call, a chain or an initializer inside a clause lays out as it does anywhere (spec § 3).
/// </summary>
internal static class QueryExpressionVisitor
{
    public static Doc Build(
        QueryExpressionSyntax query)
    {
        // A comment between the clauses has no place in the rebuilt form (spec § 3,
        // exception 7); a comment inside a clause value is that value's own to place.
        if (!CanRebuild.FromParts(
            query)
            || !CommentVisitor.HasNothingButWhitespaceInside(
                query,
                CollectionsMarshal.AsSpan(
                    ClauseValues(
                        query))))
        {
            return new DocText(
                NormalizedText.SafeFlatText(
                    query));
        }

        return new DocConcat(
            [
                BuildFrom(
                    query.FromClause),
                new DocIndent(
                    1,
                    BuildBody(
                        query.Body)),
            ]);
    }

    private static DocConcat BuildBody(
        QueryBodySyntax body)
    {
        List<Doc> docList
            = new(
                body
                    .Clauses
                    .Count
                    * 2
                    + 4);

        foreach (var clause in body.Clauses)
        {
            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    BuildClause(
                        clause));
        }

        docList
            .Add(
                DocLine.Hard);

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
                    new DocIndent(
                        1,
                        BuildBody(
                            continuation.Body)));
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

    private static string RangeVariable(
        TypeSyntax? type,
        SyntaxToken identifier)
        => type is null
        ? identifier
            .IdentifierText()
        : $"{NormalizedText.FlatText(
            type)} {identifier
            .IdentifierText()}";

    // Every clause value, continuations included: each lays out through its own visitor,
    // which places the comments inside it.
    private static List<SyntaxNode> ClauseValues(
        QueryExpressionSyntax query)
    {
        List<SyntaxNode> values =
        [
            query
                .FromClause
                .Expression,
        ];

        for (
            var body = query.Body;
            body is not null;
            body
                = body
                    .Continuation
                    ?.Body)
        {
            foreach (var clause in body.Clauses)
            {
                AddClauseValues(
                    clause,
                    values);
            }

            switch (body.SelectOrGroup)
            {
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

        return values;
    }

    private static void AddClauseValues(
        QueryClauseSyntax clause,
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
        }
    }
}
