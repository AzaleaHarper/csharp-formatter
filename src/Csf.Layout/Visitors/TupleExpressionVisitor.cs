using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a tuple literal or deconstruction target: two or more items chop one
/// per line hugged to the parentheses, the first beside <c>(</c> (spec § 3).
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

        // A tuple chops hugged to its parentheses, the first element beside `(` and each
        // later one lined up with it, through the argument list's builder, so an element's
        // comments land where an argument's do: a block comment before its comma, a `//`
        // comment after it. A comment after `(` or above the first element, after the last
        // element or before `)`, or a `(` so far right that lining up would pass the width,
        // puts the tuple in the argument list's chopped form, `(` ending its line (`)` on a
        // line of its own after a last element's `//`).
        return ArgumentListVisitor.BuildHuggedOrChopped(
            argumentDocs: ArgumentListVisitor.RenderArguments(
                tuple.Arguments,
                openParenToken: default,
                ArgumentListVisitor.RenderArgument),
            brackets: ArgumentListVisitor.RoundBrackets,
            closeLeading: ArgumentListVisitor.CloseLeading(
                tuple.CloseParenToken),
            commentAtOpen: CommentVisitor.HasTrailingComment(
                tuple.OpenParenToken)
                || CommentVisitor.HasLeadingCommentOrDirective(
                    tuple.Arguments[0]),
            openParenTrailing: CommentVisitor.BuildTrailing(
                tuple.OpenParenToken),
            separatorComments: ArgumentListVisitor.SeparatorComments(
                tuple.Arguments),
            afterClose: DocEmpty.Instance);
    }

    private static DocText BuildInline(
        TupleExpressionSyntax tuple)
        => new DocText(
            NormalizedText.SafeFlatText(
                tuple));
}
