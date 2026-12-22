using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an object, collection or array initializer <c>{ ... }</c>:
/// Allman braces with one element per line when it has any (spec § 3); an empty one
/// stays inline.
/// </summary>
/// <remarks>
/// After a header (<c>new Type</c>, <c>new[]</c>, <c>with</c>, a declaration's <c>=</c>) the
/// doc starts with a hard line so the header keeps the line above the brace; an initializer
/// that is itself an element of another (<c>{ 1, "a" }</c> in a dictionary, a row of a
/// multi-dimensional array) already stands on its own line and opens <c>{</c> there. The
/// trailing comma (spec § 12) changes the parsed tree, so
/// <see cref="Rewriters.TrailingCommaRewriter"/> adds it before layout and this visitor
/// emits only the commas the tree holds.
/// </remarks>
internal static class InitializerVisitor
{
    public static Doc Build(
        InitializerExpressionSyntax initializer)
    {
        var isAnElement
            = initializer.Parent is InitializerExpressionSyntax;

        if (initializer
            .Expressions
            .Count
            == 0)
        {
            return BuildEmpty(
                initializer,
                followsAHeader: !isAnElement && initializer.Parent is not EqualsValueClauseSyntax);
        }

        var block
            = BuildPopulated(initializer);

        // A dictionary entry of two atoms (`{ "Accept", accept }`) reads as one row: it stays
        // on its element line while that line fits in 80 columns, and past it takes the
        // block form (spec § 3, exception 10).
        if (IsAtomEntry(initializer))
        {
            return new DocGroup(
                new DocIfBreak(
                    WhenBroken: block,
                    WhenFlat: BuildRow(initializer)));
        }

        return isAnElement
            ? block
            : new DocConcat(
                [
                    DocLine.Hard,
                    block,
                ]);
    }

    private static DocConcat BuildEmpty(
        InitializerExpressionSyntax initializer,
        bool followsAHeader)
        // After a `//` comment inside the braces the `}` goes below, or the comment
        // would swallow it.
        => new DocConcat(
            [
                new DocText(
                    followsAHeader
                        ? " {"
                        : "{"),
                CommentVisitor.TrailingCommentsBeforeCloser(
                    initializer.OpenBraceToken),
                new DocText(
                    CommentVisitor.HasSameLineTrailingLineComment(
                        initializer.OpenBraceToken)
                        ? "}"
                        : " }"),
            ]);

    private static DocConcat BuildPopulated(
        InitializerExpressionSyntax initializer)
    {
        var hasTrailingComma
            = initializer
                .Expressions
                .HasTrailingComma();

        return new DocConcat(
            [
                new DocText("{"),
                CommentVisitor.SameLineTrailingComments(
                    initializer.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildInnerBody(
                        hasTrailingComma,
                        initializer)),
                DocLine.Hard,
                new DocText("}"),
            ]);
    }

    // A comment stranded before the close brace lives in that token's leading trivia;
    // dropping it fails the round-trip check.
    private static DocConcat BuildInnerBody(
        bool hasTrailingComma,
        InitializerExpressionSyntax initializer)
    {
        var docConcat
            = BuildElementList(
                initializer.Expressions,
                hasTrailingComma);

        var doc
            = CommentVisitor.BuildLeading(initializer.CloseBraceToken);

        if (doc is DocEmpty)
        {
            return docConcat;
        }

        return new DocConcat(
            [
                docConcat,
                DocLine.Hard,
                doc,
            ]);
    }

    private static DocConcat BuildElementList(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax> expressions,
        bool hasTrailingComma)
    {
        List<Doc> docList
            = new(
                expressions.Count * 5);

        for (var index = 0;
             index < expressions.Count;
             index++)
        {
            var isLast
                = index
                == expressions.Count - 1;

            docList.Add(DocLine.Hard);

            docList.Add(
                CommentVisitor.BuildLeading(expressions[index]));

            docList.Add(
                ExpressionVisitor.Build(expressions[index]));

            if (!isLast || hasTrailingComma)
            {
                docList.Add(
                    new DocText(","));
            }

            // Roslyn parks a comment after the comma in the separator's trailing trivia,
            // not the entry's; emitted after the `,` so it stays on the same line.
            docList.Add(
                TrailingComment(
                    expressions,
                    index));
        }

        return new DocConcat(docList);
    }

    private static Doc TrailingComment(
        Microsoft.CodeAnalysis.SeparatedSyntaxList<Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax> expressions,
        int index)
    {
        // Both render, the entry's first: `A = 1 /* x */, // y` has one in each.
        if (index < expressions.SeparatorCount)
        {
            return new DocConcat(
                [
                    CommentVisitor.BuildTrailing(expressions[index]),
                    CommentVisitor.BuildTrailing(
                        expressions.GetSeparator(index)),
                ]);
        }

        return CommentVisitor.BuildTrailing(expressions[index]);
    }

    // Two atoms, nothing spanning lines, and no comment or directive inside the braces: one
    // before `{` or after `}` belongs to the enclosing list, which places it either way.
    private static bool IsAtomEntry(
        InitializerExpressionSyntax initializer)
        => initializer.IsKind(SyntaxKind.ComplexElementInitializerExpression)
        && initializer
            .Expressions
            .Count
            == 2
        && initializer
            .Expressions
            .All(Atoms.IsAtom)
        && !NormalizedText.HasMultiLineToken(initializer)
        && !initializer
            .DescendantTokens()
            .Any(
                token => token != initializer.OpenBraceToken
                    && token
                        .LeadingTrivia
                        .Any(IsCommentOrDirective)
                    || token != initializer.CloseBraceToken
                        && token
                            .TrailingTrivia
                            .Any(IsCommentOrDirective));

    private static bool IsCommentOrDirective(
        SyntaxTrivia trivia)
        => CommentTrivia.IsAny(trivia)
        || trivia.IsDirective;

    private static DocConcat BuildRow(
        InitializerExpressionSyntax initializer)
        => new DocConcat(
            [
                new DocText("{ "),
                ExpressionVisitor.Build(initializer.Expressions[0]),
                new DocText(", "),
                ExpressionVisitor.Build(initializer.Expressions[1]),
                new DocText(" }"),
            ]);
}
