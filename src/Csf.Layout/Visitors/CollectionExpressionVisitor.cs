using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a collection expression: one or more elements chop one per line
/// with <c>]</c> on its own line, an empty <c>[]</c> stays inline (spec § 3).
/// </summary>
/// <remarks>
/// <see cref="Build"/> emits no leading hard line, since the surrounding argument or
/// value position places the <c>[</c>; <see cref="BuildBlock"/> does, for a value that
/// opens <c>[</c> on the line below its <c>=</c>.
/// </remarks>
internal static class CollectionExpressionVisitor
{
    public static Doc Build(
        CollectionExpressionSyntax collection)
    {
        if (collection.Elements.Count == 0)
        {
            return BuildEmpty(
                collection);
        }

        return BuildChopped(
            collection);
    }

    // A comment inside empty brackets takes the shape of an empty block whose `}` carries
    // one.
    private static Doc BuildEmpty(
        CollectionExpressionSyntax collection)
    {
        var doc
            = CommentVisitor
                .BuildLeading(
                    collection
                        .CloseBracketToken);

        if (doc is DocEmpty)
        {
            return CommentVisitor
                .TokenThen(
                    "[",
                    collection
                        .OpenBracketToken,
                    new DocText(
                        "]"));
        }

        return new DocConcat(
            [
                new DocText(
                    "["),
                CommentVisitor
                    .SameLineTrailingComments(
                        collection
                            .OpenBracketToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            DocLine.Hard,
                            doc,
                        ])),
                DocLine.Hard,
                new DocText(
                    "]"),
            ]);
    }

    private static DocConcat BuildChopped(
        CollectionExpressionSyntax collection)
        => new DocConcat(
            [
                new DocText(
                    "["),
                CommentVisitor
                    .SameLineTrailingComments(
                        collection
                            .OpenBracketToken),
                new DocIndent(
                    1,
                    BuildElementList(
                        collection)),
                DocLine.Hard,
                new DocText(
                    "]"),
            ]);

    /// <summary>
    /// Builds the block form of a collection expression used as a value: a leading hard
    /// line, then <c>[</c> and <c>]</c> each on their own line (spec § 3).
    /// </summary>
    public static Doc BuildBlock(
        CollectionExpressionSyntax collection)
    {
        if (collection.Elements.Count == 0)
        {
            return CommentVisitor
                .TokenThen(
                    "[",
                    collection
                        .OpenBracketToken,
                    new DocText(
                        "]"));
        }

        return new DocConcat(
            [
                DocLine.Hard,
                new DocText(
                    "["),
                CommentVisitor
                    .SameLineTrailingComments(
                        collection
                            .OpenBracketToken),
                new DocIndent(
                    1,
                    BuildElementList(
                        collection)),
                DocLine.Hard,
                new DocText(
                    "]"),
            ]);
    }

    private static DocConcat BuildElementList(
        CollectionExpressionSyntax collection)
    {
        var elements
            = collection
                .Elements;

        var hasTrailingComma
            = elements
                .HasTrailingComma();

        List<Doc> docList
            = new(
                elements.Count * 5
                    + 1);

        for (
            var index = 0;
            index < elements.Count;
            index++)
        {
            var isLast
                = index
                    == elements.Count - 1;

            docList
                .Add(
                    DocLine.Hard);

            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            elements[index]));

            docList
                .Add(
                    BuildElement(
                        elements[index]));

            // The trailing-comma rule (spec § 6) does not cover a collection expression, so
            // the comma is kept as written.
            if (!isLast
                || hasTrailingComma)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }

            docList
                .Add(
                    TrailingComment(
                        elements,
                        index));
        }

        return new DocConcat(
            docList);
    }

    private static Doc BuildElement(
        CollectionElementSyntax element)
        => element switch
        {
            ExpressionElementSyntax expressionElement => ExpressionVisitor
                .Build(
                    expressionElement
                        .Expression),
            SpreadElementSyntax spread => new DocConcat(
                [
                    new DocText(
                        ".."),
                    ExpressionVisitor
                        .Build(
                            spread
                                .Expression)
                ]),
            WithElementSyntax withElement => BuildWithElement(
                withElement),
            _ => throw new NotImplementedException(
                $"collection element kind {element.GetType().Name} is not supported"),
        };

    // `with(…)` is not an invocation, so it borrows the argument-list layout directly.
    private static DocConcat BuildWithElement(
        WithElementSyntax withElement)
        => new DocConcat(
            [
                new DocText(
                    "with"),
                ArgumentListVisitor
                    .Build(
                        withElement
                            .ArgumentList),
            ]);

    private static Doc TrailingComment(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<CollectionElementSyntax> elements,
        int index)
    {
        if (index < elements.SeparatorCount)
        {
            var doc
                = CommentVisitor
                    .BuildTrailing(
                        elements
                            .GetSeparator(
                                index));

            if (doc is not DocEmpty)
            {
                return doc;
            }
        }

        return CommentVisitor
            .BuildTrailing(
                elements[index]);
    }
}
