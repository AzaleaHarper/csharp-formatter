using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a collection expression: one or more elements chop one per line
/// with <c>]</c> on its own line at the <c>[</c> column, an empty <c>[]</c> stays inline
/// (spec § 3).
/// </summary>
/// <remarks>
/// <see cref="Build"/> emits no leading hard line, for a position that already starts a
/// line (an argument, an element); <see cref="BuildBlock"/> does, for a value that follows
/// something on its line (<c>=</c>, <c>return</c>, <c>=&gt;</c>, a pair's operator) and
/// opens <c>[</c> on the line below it as an Allman brace does.
/// </remarks>
internal static class CollectionExpressionVisitor
{
    public static Doc Build(
        CollectionExpressionSyntax collection)
    {
        if (collection
            .Elements
            .Count
            == 0)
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
            = CommentVisitor.BuildLeading(
                collection.CloseBracketToken);

        if (doc is DocEmpty)
        {
            return CommentVisitor.TokenThen(
                "[",
                collection.OpenBracketToken,
                new DocText(
                    "]"));
        }

        return new DocConcat(
            [
                new DocText(
                    "["),
                CommentVisitor.SameLineTrailingComments(
                    collection.OpenBracketToken),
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
                CommentVisitor.SameLineTrailingComments(
                    collection.OpenBracketToken),
                new DocIndent(
                    1,
                    BuildElementList(
                        collection)),
                DocLine.Hard,
                new DocText(
                    "]"),
            ]);

    /// <summary>
    /// True when <paramref name="value"/> is a collection expression with elements, which
    /// opens <c>[</c> on the line below whatever precedes it on its line (spec § 3).
    /// </summary>
    public static bool OpensBelow(
        ExpressionSyntax value)
        => value is CollectionExpressionSyntax
        {
            Elements.Count: > 0,
        };

    /// <summary>
    /// True when the first line of <paramref name="value"/> ends where a collection
    /// expression or a list pattern opens <c>[</c> below it: the collection itself, a list
    /// pattern after <c>is</c>, a pair whose right operand is such a collection, any of them
    /// behind <c>!</c> or parentheses. After <c>return</c>, a lambda's or an arm's
    /// <c>=&gt;</c> the block is then indented one level from the line it opens on (spec § 3).
    /// </summary>
    public static bool OpensBelowItsFirstLine(
        ExpressionSyntax value)
        => value switch
        {
            CollectionExpressionSyntax collection => OpensBelow(
                collection),
            IsPatternExpressionSyntax
            {
                Pattern: ListPatternSyntax
                {
                    Patterns.Count: > 0,
                },
            } => true,
            BinaryExpressionSyntax binary => BinaryExpressionVisitor.StaysWhole(
                binary)
                && OpensBelow(
                    binary.Right),
            PrefixUnaryExpressionSyntax prefix => OpensBelowItsFirstLine(
                prefix.Operand),
            ParenthesizedExpressionSyntax parenthesized => OpensBelowItsFirstLine(
                parenthesized.Expression),
            _ => false,
        };

    /// <summary>
    /// Builds the block form of a collection expression with elements used as a value: a
    /// leading hard line, then <c>[</c> and <c>]</c> each on their own line, with the
    /// same-line comment the expression owns after <c>]</c> (spec § 3).
    /// </summary>
    public static Doc BuildBlock(
        CollectionExpressionSyntax collection)
        => new DocConcat(
            [
                DocLine.Hard,
                BuildChopped(
                    collection),
                CommentVisitor.OwnedTrailingComment(
                    collection),
            ]);

    private static DocConcat BuildElementList(
        CollectionExpressionSyntax collection)
    {
        var elements
            = collection.Elements;

        var hasTrailingComma
            = elements.HasTrailingComma();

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
                    CommentVisitor.BuildLeading(
                        elements[index]));

            docList
                .Add(
                    BuildElement(
                        elements[index]));

            if (!isLast || hasTrailingComma)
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
            ExpressionElementSyntax expressionElement => ExpressionVisitor.Build(
                expressionElement.Expression),
            SpreadElementSyntax spread => new DocConcat(
                [
                    new DocText(
                        ".."),
                    ExpressionVisitor.Build(
                        spread.Expression),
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
                ArgumentListVisitor.Build(
                    withElement.ArgumentList),
            ]);

    private static Doc TrailingComment(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<CollectionElementSyntax> elements,
        int index)
    {
        if (index < elements.SeparatorCount)
        {
            var doc
                = CommentVisitor.BuildTrailing(
                    elements
                        .GetSeparator(
                            index));

            if (doc is not DocEmpty)
            {
                return doc;
            }
        }

        return CommentVisitor.BuildTrailing(
            elements[index]);
    }
}
