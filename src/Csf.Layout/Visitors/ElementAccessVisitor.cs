using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an element access <c>receiver[args]</c>: the receiver and its
/// brackets are one unit (spec § 3); atom indexes stay one text with no inner spaces
/// (spec § 9), and a list with an index that has parts chops as an argument list does.
/// </summary>
internal static class ElementAccessVisitor
{
    public static Doc Build(
        ElementAccessExpressionSyntax elementAccess)
        => new DocConcat(
            [
                ExpressionVisitor.Build(
                    elementAccess.Expression),
                BuildBrackets(
                    elementAccess.ArgumentList),
            ]);

    /// <summary>
    /// The bracketed index list: one text when every index is an atom, else laid out as
    /// an argument list is, <c>[</c> ending the line, one index per line one level in and
    /// <c>]</c> hugging the last (spec § 3, exception 3).
    /// </summary>
    public static Doc BuildBrackets(
        BracketedArgumentListSyntax argumentList)
    {
        if (StaysText(
            argumentList))
        {
            return new DocText(
                NormalizedText.SafeFlatText(
                    argumentList));
        }

        if (SoleTupleKey(
            argumentList) is { } tuple)
        {
            return new DocConcat(
                [
                    new DocText(
                        "["),
                    TupleExpressionVisitor.Build(
                        tuple),
                    new DocText(
                        "]"),
                ]);
        }

        return ArgumentListVisitor.BuildChopped(
            argumentDocs: ArgumentListVisitor.RenderArguments(
                argumentList.Arguments,
                argumentList.OpenBracketToken,
                ArgumentListVisitor.RenderArgument),
            brackets: ArgumentListVisitor.SquareBrackets,
            comments: ArgumentListVisitor.ListComments.Of(
                close: argumentList.CloseBracketToken,
                items: argumentList.Arguments,
                open: argumentList.OpenBracketToken),
            linePrefix: "");
    }

    // A lone tuple key opens on the bracket's line, `[(`, and its items chop one level in
    // with `)]` hugging the last (the owner's ruling, 2026-12-17): the tuple is the key, so
    // a line holding only `(` between the bracket and the items says nothing.
    private static TupleExpressionSyntax? SoleTupleKey(
        BracketedArgumentListSyntax argumentList)
        => argumentList.Arguments is
        [

            {
                NameColon: null,
                RefKindKeyword.RawKind: 0,
                Expression: TupleExpressionSyntax tuple,
            },
        ]
        ? tuple
        : null;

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
        => Atoms.EveryIndexIsAnAtom(
            argumentList)
        || SemanticContext.InFlatInterpolationHole
        || !CommentVisitor.HasNothingButWhitespaceInside(
            argumentList);
}
