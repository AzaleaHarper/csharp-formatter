using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a member access; a chain of two or more links chops one link per line
/// (spec § 4), in the same shape as an invocation chain.
/// </summary>
/// <remarks>
/// When this node is not a chain root (it sits below an outer invocation or member access),
/// <see cref="ChainChop"/> on the outer node owns the layout and this returns the inline form.
/// </remarks>
internal static class MemberAccessVisitor
{
    public static Doc Build(
        MemberAccessExpressionSyntax memberAccess)
        => ChainChop
            .TryBuild(
                memberAccess)
            ?? BuildInline(
                memberAccess);

    private static DocConcat BuildInline(
        MemberAccessExpressionSyntax memberAccess)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        memberAccess
                            .Expression),
                DotComment(
                    memberAccess
                        .OperatorToken),
                CommentVisitor
                    .TokenThen(
                        memberAccess
                            .OperatorToken
                            .Text,
                        memberAccess
                            .OperatorToken,
                        new DocText(
                            SimpleNameRendering
                                .TextWithoutTrivia(
                                    memberAccess
                                        .Name))),
            ]);

    /// <summary>
    /// A comment between the receiver and the <c>.</c> of a chain too short for
    /// <see cref="ChainChop"/> sits in the dot token's leading trivia; it goes on its own line
    /// before the dot or it is lost.
    /// </summary>
    private static Doc DotComment(
        SyntaxToken operatorToken)
    {
        var doc
            = CommentVisitor
                .BuildLeading(
                    operatorToken);

        if (doc is DocEmpty)
        {
            return DocEmpty.Instance;
        }

        return new DocConcat(
            [
                DocLine.Hard,
                doc
            ]);
    }
}
