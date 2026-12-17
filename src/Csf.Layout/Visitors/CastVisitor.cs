using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a cast expression, <c>(Type)expr</c>, with no space inside or after
/// the parentheses (spec § 9).
/// </summary>
internal static class CastVisitor
{
    public static Doc Build(
        CastExpressionSyntax cast)
        => new DocConcat(
            [
                CommentVisitor
                    .TokenThen(
                        "(",
                        cast
                            .OpenParenToken,
                        new DocText(
                            TypeReferenceVisitor
                                .Render(
                                    cast
                                        .Type))),
                CommentVisitor
                    .TrailingCommentsBeforeCloser(
                        cast
                            .Type
                            .GetLastToken()),
                CommentVisitor
                    .TokenThen(
                        ")",
                        cast
                            .CloseParenToken,
                        ExpressionVisitor
                            .Build(
                                cast
                                    .Expression)),
            ]);
}
