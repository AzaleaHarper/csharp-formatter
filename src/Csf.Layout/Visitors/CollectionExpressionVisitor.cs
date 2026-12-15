using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a C# 12 collection expression: <c>[1, 2, 3]</c>. Spec § 4.3
/// (chop_always when ≥ 1 element; empty <c>[]</c> stays inline) — same rule as
/// argument lists and initializer braces, just with square brackets. Plan 2 /
/// Task 17.
/// </summary>
/// <remarks>
/// Each element is a <see cref="CollectionElementSyntax"/> — a plain
/// <see cref="ExpressionElementSyntax"/>, a <see cref="SpreadElementSyntax"/>
/// (<c>..source</c>) or a C# 15 <see cref="WithElementSyntax"/>
/// (<c>with(comparer)</c>). The element renders via
/// <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>
/// for the spread prefix and recurses through <see cref="ExpressionVisitor"/>
/// for the underlying expression so nested invocations / nested collection
/// literals chop independently.
///
/// Unlike the brace initializer, a collection expression does NOT emit a
/// leading hard line — its surrounding context (an argument, an assignment
/// RHS) controls placement. The chopped form is
/// <c>[\n    e1,\n    e2,\n    eN\n]</c> — the closing <c>]</c> sits on its own
/// line, aligned with the <c>[</c> (the same Allman shape as the block form,
/// minus the leading hard line).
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

    // An empty `[]` becomes `[ // comment ]` (indented + own-line layout) when
    // the close-bracket carries a stranded comment — same shape as
    // BlockVisitor.BuildEmpty for an empty method body whose `}` has a leading
    // comment. Without this branch the renderer drops the comment and round-trip
    // fails.
    private static Doc BuildEmpty(
        CollectionExpressionSyntax collection)
    {
        var doc
            = CommentVisitor
                .BuildLeading(
                    collection.CloseBracketToken);

        if (doc is DocEmpty)
        {
            // `[/* why */]` keeps its comment; without one this is the `[]` it always was.
            return CommentVisitor
                .TokenThen(
                    "[",
                    collection.OpenBracketToken,
                    new DocText(
                        "]"));
        }

        return new DocConcat(
            [
                new DocText(
                    "["),
                CommentVisitor
                    .SameLineTrailingComments(
                        collection.OpenBracketToken),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            doc,
                        ])),
                new DocLine(
                    LineMode.Hard),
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
                        collection.OpenBracketToken),
                new DocIndent(
                    1,
                    BuildElementList(
                        collection)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "]"),
            ]);

    /// <summary>
    /// Builds the block form for a collection expression used as an initializer or
    /// assignment value: <c>[</c> and <c>]</c> each on their own line, aligned with
    /// the enclosing statement, elements one level deeper — the Allman shape
    /// <see cref="InitializerVisitor"/> uses for object-initializer braces. The
    /// leading hard line lets the caller place <c>[</c> below the <c>= </c> on the
    /// previous line. Empty <c>[]</c> stays inline.
    /// </summary>
    public static Doc BuildBlock(
        CollectionExpressionSyntax collection)
    {
        if (collection.Elements.Count == 0)
        {
            // `[/* why */]` keeps its comment; without one this is the `[]` it always was.
            return CommentVisitor
                .TokenThen(
                    "[",
                    collection.OpenBracketToken,
                    new DocText(
                        "]"));
        }

        return new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "["),
                CommentVisitor
                    .SameLineTrailingComments(
                        collection.OpenBracketToken),
                new DocIndent(
                    1,
                    BuildElementList(
                        collection)),
                new DocLine(
                    LineMode.Hard),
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
                elements.Count * 5 + 1);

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
                    new DocLine(
                        LineMode.Hard));

            // An own-line comment above an element (`// note\n2`) is parked in the
            // element's leading trivia — emit it on its own line(s) above so it
            // survives the round-trip.
            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            elements[index]));

            docList
                .Add(
                    BuildElement(
                        elements[index]));

            // Trailing comma preserved when the author wrote one (spec § 4.6:
            // "trailing comma required on every multi-element list"). Plan 3's
            // rewriter will make this unconditional; until then we preserve.
            if (!isLast
                || hasTrailingComma)
            {
                docList
                    .Add(
                        new DocText(
                            ","));
            }

            // A `// note` stranded after this element's comma is parked on the
            // separator's trailing trivia — emit it after the `,` on the same line.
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
            ExpressionElementSyntax expressionElement =>
                ExpressionVisitor
                    .Build(
                        expressionElement.Expression),
            SpreadElementSyntax spread =>
                new DocConcat(
                    [
                        new DocText(
                            ".."),
                        ExpressionVisitor
                            .Build(
                                spread.Expression)
                    ]),
            WithElementSyntax withElement => BuildWithElement(
                withElement),
            _ =>
                throw new NotImplementedException(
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
                        withElement.ArgumentList),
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
