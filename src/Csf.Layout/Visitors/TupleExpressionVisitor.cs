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
        if (tuple
            .Arguments
            .Count
            < 2)
        {
            return BuildInline(
                tuple);
        }

        // A tuple chops as an argument list does, through the same builder, so an element's
        // comments land where an argument's do: a block comment before its comma, a `//`
        // comment after it, and `)` on a line of its own after a last element's `//`. One
        // difference: a comment right after `(` stays on that line, as after any other
        // opener, rather than becoming the first element's label.
        return ArgumentListVisitor.BuildChopped(
            argumentDocs: ArgumentListVisitor.RenderArguments(
                tuple.Arguments,
                openParenToken: default,
                ArgumentListVisitor.RenderArgument),
            brackets: ArgumentListVisitor.RoundBrackets,
            closeLeading: ArgumentListVisitor.CloseLeading(
                tuple.CloseParenToken),
            linePrefix: "",
            openParenTrailing: CommentVisitor.BuildTrailing(
                tuple.OpenParenToken),
            separatorComments: ArgumentListVisitor.SeparatorComments(
                tuple.Arguments));
    }

    private static DocText BuildInline(
        TupleExpressionSyntax tuple)
        => new DocText(
            NormalizedText.SafeFlatText(
                tuple));
}
