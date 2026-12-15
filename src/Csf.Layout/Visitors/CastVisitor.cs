using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a cast expression: <c>(Type)expr</c>. Spec § 4.9 — no space inside
/// the parentheses, no space between the closing paren and the expression.
/// </summary>
/// <remarks>
/// Plan 2 / Task 16. The type renders via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>
/// since generic-type layout (<c>(List&lt;int&gt;)x</c>) is owned by Task 20. The cast
/// expression recurses via <see cref="ExpressionVisitor"/>.
/// </remarks>
internal static class CastVisitor
{
    public static Doc Build(
        CastExpressionSyntax cast)
        => new DocConcat(
            [
                // A comment after `(`, after the type or after `)` stays where it was written.
                CommentVisitor
                    .TokenThen(
                        "(",
                        cast.OpenParenToken,
                        new DocText(
                            TypeReferenceVisitor
                                .Render(
                                    cast.Type))),
                CommentVisitor
                    .TrailingCommentsBeforeCloser(
                        cast
                            .Type
                            .GetLastToken()),
                CommentVisitor
                    .TokenThen(
                        ")",
                        cast.CloseParenToken,
                        ExpressionVisitor
                            .Build(
                                cast.Expression)),
            ]);
}
