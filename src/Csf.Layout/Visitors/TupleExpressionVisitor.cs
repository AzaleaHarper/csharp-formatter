using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a <see cref="TupleExpressionSyntax"/> — the parenthesized
/// comma-separated form used for tuple literals (<c>(1, 2)</c>) AND for
/// non-<c>var</c> tuple-deconstruction LHS (<c>(a, b) = Find();</c>). Spec
/// § 4.3 — chop_always when ≥ 2 items; one-item tuples are unusual but render
/// inline.
/// </summary>
/// <remarks>
/// Plan 2 / Task 18. The chopped shape mirrors the argument-list chopper:
/// <c>(\n    item1,\n    item2,\n    itemN)</c> — items at +1 indent, closing
/// <c>)</c> glued to the last item, no trailing comma (C# disallows it on
/// tuple expressions).
/// <para>
/// The <c>var (a, b) = …</c> form is NOT a tuple expression — Roslyn parses it
/// as <see cref="DeclarationExpressionSyntax"/> wrapping a
/// <see cref="ParenthesizedVariableDesignationSyntax"/>; that's
/// <see cref="DeclarationExpressionVisitor"/>'s problem, not ours.
/// </para>
/// </remarks>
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
            tuple.OpenParenToken,
            tuple
                .Arguments
                .Select(
                    BuildArgument)
                .ToList(),
            SeparatorComments(
                tuple.Arguments));
    }

    private static DocText BuildInline(
        TupleExpressionSyntax tuple)
        => new DocText(
            NormalizedText
                .SafeNormalizedText(
                    tuple)
                .Trim());

    private static Doc BuildChopped(
        SyntaxToken openParen,
        List<Doc> argumentDocs,
        IReadOnlyList<Doc> separatorComments)
        // A comment after the `(` hangs on its line (`( /* why */`), the items below as ever.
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
                argumentDocs.Count * 4 + 1);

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
                    new DocLine(
                        LineMode.Hard));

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
        // Tuple element prefix: only `name: ` (named tuple element) is supported —
        // ref-kinds are not legal on tuple elements. Positional elements have no
        // prefix.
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
                    argument.Expression);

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
        // A `// note` stranded between a tuple element's `,` and the next element
        // (`_, // StepLifetime`) is parked on the separator comma's trailing trivia.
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
