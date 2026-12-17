using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a tuple literal or deconstruction target: two or more items chop one
/// per line (spec § 3).
/// </summary>
internal static class TupleExpressionVisitor
{
    public static Doc Build(
        TupleExpressionSyntax tuple)
    {
        if (tuple.Arguments.Count < 2)
        {
            return BuildInline(
                tuple);
        }

        return BuildChopped(
            tuple
                .OpenParenToken,
            tuple
                .Arguments
                .Select(
                    BuildArgument)
                .ToList(),
            SeparatorComments(
                tuple
                    .Arguments));
    }

    private static DocText BuildInline(
        TupleExpressionSyntax tuple)
        => new DocText(
            NormalizedText
                .SafeFlatText(
                    tuple));

    private static Doc BuildChopped(
        SyntaxToken openParen,
        List<Doc> argumentDocs,
        IReadOnlyList<Doc> separatorComments)
        => CommentVisitor
            .TokenThen(
                "(",
                openParen,
                new DocIndent(
                    1,
                    BuildChoppedItems(
                        argumentDocs,
                        separatorComments)),
                restOpensItsOwnLine: true);

    private static DocConcat BuildChoppedItems(
        List<Doc> argumentDocs,
        IReadOnlyList<Doc> separatorComments)
    {
        List<Doc> docList
            = new(
                argumentDocs.Count * 4
                    + 1);

        for (
            var index = 0;
            index < argumentDocs.Count;
            index++)
        {
            var isLast
                = index
                    == argumentDocs.Count - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    argumentDocs[index]);

            docList
                .Add(
                    new DocText(
                        isLast
                            ? ")"
                            : ","));

            docList
                .Add(
                    separatorComments[index]);
        }

        return new DocConcat(
            docList);
    }

    private static Doc BuildArgument(
        ArgumentSyntax argument)
    {
        // Only `name:` can prefix a tuple element; ref kinds are not legal there.
        var prefix
            = argument
                .NameColon is null
                ? ""
                : $"{argument
                    .NameColon
                    .Name
                    .Identifier
                    .IdentifierText()}: ";

        var doc
            = ExpressionVisitor
                .Build(
                    argument
                        .Expression);

        if (prefix.Length == 0)
        {
            return doc;
        }

        return new DocConcat(
            [
                new DocText(
                    prefix),
                doc
            ]);
    }

    private static Doc[] SeparatorComments(
        SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        // A `// note` after an element's comma sits on the separator's trailing trivia.
        var comments
            = new Doc[arguments.Count];

        for (
            var index = 0;
            index < arguments.Count;
            index++)
        {
            comments[index]
                = index < arguments.SeparatorCount
                    ? CommentVisitor
                        .BuildTrailing(
                            arguments
                                .GetSeparator(
                                    index))
                    : DocEmpty.Instance;
        }

        return comments;
    }
}
