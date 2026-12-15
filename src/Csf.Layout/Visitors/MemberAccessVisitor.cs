using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a member-access expression: <c>receiver.Name</c> (or the rare
/// pointer form <c>p-&gt;Name</c>). Spec § 4.4 — a member-access chain of 2 or more
/// <c>.</c> operators chops, identical in shape to an invocation chain.
/// </summary>
/// <remarks>
/// Plan 2 / Task 15. Recurses into the receiver via <see cref="ExpressionVisitor"/>.
/// The member name (<see cref="SimpleNameSyntax"/>, including <see cref="GenericNameSyntax"/>)
/// renders via <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/>.
///
/// Chain-chop (spec § 4.4): a bare property/field chain (<c>expected.ww.ww.ww</c>) is a
/// chain just as much as a fluent-call chain. When this <c>MemberAccess</c> is the root
/// of a chain of 2+ <c>.</c> operators it routes through the shared
/// <see cref="ChainChop"/> — the receiver stays on its line and each <c>.accessor</c>
/// goes on its own continuation line. A single <c>.</c> (<c>obj.Foo</c>) stays inline.
/// When this node is not a chain root (it sits below an outer invocation or member
/// access) <see cref="ChainChop"/> on that outer node owns the layout and this returns
/// the inline form.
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
                        memberAccess.Expression),
                DotComment(
                    memberAccess.OperatorToken),
                CommentVisitor
                    .TokenThen(
                        memberAccess
                            .OperatorToken
                            .Text,
                        memberAccess.OperatorToken,
                        new DocText(
                            SimpleNameRendering
                                .TextWithoutTrivia(
                                    memberAccess.Name))),
            ]);

    /// <summary>
    /// A <c>//</c> / <c>/* */</c> comment stranded between the receiver and the
    /// <c>.</c> of a member access (a comment mid a short fluent call that is too
    /// short — fewer than two segments — for the chain chopper to handle) is parked
    /// in the dot token's leading trivia. Emit it on its own line(s) before the dot
    /// so it survives the round-trip; whitespace-only trivia yields no break.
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
                new DocLine(
                    LineMode.Hard),
                doc
            ]);
    }
}
