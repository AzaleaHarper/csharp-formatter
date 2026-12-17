using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an element access <c>receiver[args]</c>: the receiver and its
/// brackets are one unit (spec § 3), the bracketed list never chops and takes no inner
/// spaces (spec § 9), and an index that is not an atom lays out inside the brackets as
/// it would anywhere.
/// </summary>
internal static class ElementAccessVisitor
{
    public static Doc Build(
        ElementAccessExpressionSyntax elementAccess)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        elementAccess
                            .Expression),
                BuildBrackets(
                    elementAccess
                        .ArgumentList),
            ]);

    /// <summary>
    /// The bracketed index list: one text when every index is an atom, else <c>[</c>, each
    /// index laid out as the same expression is anywhere, <c>]</c>.
    /// </summary>
    public static Doc BuildBrackets(
        BracketedArgumentListSyntax argumentList)
    {
        if (StaysText(
            argumentList))
        {
            return new DocText(
                NormalizedText
                    .SafeFlatText(
                        argumentList));
        }

        List<Doc> docList
            = new(
                argumentList.Arguments.Count * 2
                    + 1)
            {
                new DocText(
                    "["),
            };

        for (
            var index = 0;
            index < argumentList.Arguments.Count;
            index++)
        {
            if (index > 0)
            {
                docList
                    .Add(
                        new DocText(
                            ", "));
            }

            docList
                .Add(
                    ArgumentListVisitor
                        .RenderArgument(
                            argumentList.Arguments[index]));
        }

        docList
            .Add(
                new DocText(
                    "]"));

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// <see cref="BuildBrackets"/> for the brackets glued to a chopped chain link: the
    /// link's line is indented by literal text, not a <see cref="DocIndent"/>, so an index
    /// that breaks inside the brackets needs its own level to land past that line.
    /// </summary>
    public static Doc BuildBracketsAfterChoppedLink(
        BracketedArgumentListSyntax argumentList)
        => StaysText(
            argumentList)
            ? BuildBrackets(
                argumentList)
            : new DocIndent(
                1,
                BuildBrackets(
                    argumentList));

    // A comment inside the brackets has no place in the built form, so the text keeps it
    // (spec § 3); a hole below C# 11 must stay on one physical line (CS8967).
    private static bool StaysText(
        BracketedArgumentListSyntax argumentList)
        => Atoms
            .EveryIndexIsAnAtom(
                argumentList)
            || SemanticContext.InFlatInterpolationHole
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    argumentList);
}
