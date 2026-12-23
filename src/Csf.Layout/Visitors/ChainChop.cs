using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out a member-access chain (spec § 4): a link whose receiver is a value starts a
/// line of its own, one level in from the receiver; a link whose receiver is a type or a
/// namespace stays on its receiver's line, as <see cref="ReceiverClassifier"/> decides. A
/// single link that makes an atom with its receiver (<c>o.Id</c>, <c>o.Reset()</c>, spec
/// § 3) never leaves it, nor does a single call on an atom (<c>_orders.Add(order)</c>); a
/// single member link on a receiver with parts leaves it only when the receiver breaks
/// (<c>Make(</c> / <c>    1,</c> / <c>    2)</c> / <c>    .Id</c>).
/// </summary>
/// <remarks>
/// <see cref="InvocationVisitor"/> and <see cref="MemberAccessVisitor"/> both route
/// through <see cref="TryBuild"/>, so a property chain and a fluent-call chain take the
/// same shape. A <c>?.</c> chain is a <see cref="ConditionalAccessExpressionSyntax"/> and
/// belongs to <see cref="ConditionalAccessVisitor"/>. A qualified type name is a
/// <see cref="NameSyntax"/>, never an expression, so its dots are never links. An index
/// or a <c>!</c> after a link is glued to that link (spec § 4), so <c>o.Items[i].Id</c>
/// is a chain of two.
/// </remarks>
internal static class ChainChop
{
    // The dot indent is literal text in the file's indent unit, not a DocIndent, so that
    // DocShape.LastLineIndent reads it as one level at the start of a line.
    private static string ChainDotIndentText
        => SemanticContext.IndentUnit;

    /// <summary>
    /// Whether a single call on <paramref name="receiver"/> stays on the receiver's line: an
    /// atom that is not itself a call or an object creation, since a call on one of those
    /// (<c>Make().Add(x)</c>, <c>new Builder().Add(x)</c>) is a chain of two calls and breaks as
    /// one (spec § 4).
    /// </summary>
    internal static bool KeepsASingleCallOnItsLine(
        ExpressionSyntax receiver)
        => receiver is not (InvocationExpressionSyntax
        or BaseObjectCreationExpressionSyntax)
        && Atoms.IsAtom(receiver);

    /// <summary>
    /// Builds the chopped layout of the chain rooted at <paramref name="expression"/>, or
    /// returns null when no link chops so the caller renders the inline form.
    /// </summary>
    public static Doc? TryBuild(
        ExpressionSyntax expression)
    {
        // A hole below C# 11 must stay on one physical line (CS8967).
        if (SemanticContext.InFlatInterpolationHole)
        {
            return null;
        }

        if (TryFlattenChain(expression) is not { } chainLayout)
        {
            return null;
        }

        // A single call on an atom keeps its link on the receiver's line, as a call on a type
        // does, while `receiver.Name(` fits in 80 columns; a call with no arguments, while
        // its whole line fits or the link on a line of its own would not help.
        return chainLayout.KeepsLinkWhenItFits
            ? new DocFirstFit(
                Fallback: BuildChain(
                    chainLayout,
                    linksChop: true),
                Head: HeadOf(chainLayout),
                Preferred: BuildChain(
                    chainLayout,
                    linksChop: false))
            : BuildChain(
                chainLayout,
                linksChop: true);
    }

    private static ChainLayout? TryFlattenChain(
        ExpressionSyntax root)
    {
        List<ChainSegment> segments
            = new();

        var expressionSyntax
            = root;

        while (TryExtractSegment(
            expressionSyntax,
            out var inner,
            out var segment))
        {
            segments.Add(segment);

            expressionSyntax
                = inner;
        }

        if (segments.Count == 0
            || segments.Count == 1
                && Atoms.IsAtom(root))
        {
            return null;
        }

        // The trailing comment of the chain's own last token belongs to the caller, which
        // splices it after its own separator; emitted here too it would print twice.
        segments[0]
            = segments[0] with
            {
                TrailingComment = DocEmpty.Instance,
            };

        if (!AnySegmentChops(segments))
        {
            return null;
        }

        // The receiver is built only once the chain is known to chop: the caller's inline
        // form builds it itself otherwise.
        var receiver
            = ExpressionVisitor.Build(expressionSyntax);

        // A single member link on a receiver with parts (`Make(1).Id`, `(a + b).Id`) is no
        // atom, yet it leaves the receiver only when the receiver itself breaks: a link on a
        // one-line receiver has no line of its own to start (spec § 4).
        if (segments.Count == 1
            && segments[0].ArgumentList is null
            && !DocShape.IsMultiLine(receiver))
        {
            return null;
        }

        segments.Reverse();

        // A single call on an atom (`_orders.Add(order)`, `this.Save(` / `    order,` /
        // `    token)`) keeps its link on the receiver's line while it fits; a chain of two or
        // more links breaks from its first value receiver on (spec § 4). A comment before
        // the dot needs the link's own line.
        return new ChainLayout(
            KeepsLinkWhenItFits: segments.Count == 1
                && KeepsASingleCallOnItsLine(expressionSyntax)
                && segments[0].LeadingComment is DocEmpty,
            Receiver: receiver,
            Segments: segments);
    }

    private static bool TryExtractSegment(
        ExpressionSyntax expression,
        out ExpressionSyntax inner,
        out ChainSegment segment)
    {
        var core
            = CoreOf(expression);

        if (core is InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax invokedMember,
            } invocation
            && !LineCommentAfterDot(invokedMember))
        {
            inner
                = invokedMember.Expression;

            segment
                = SegmentFrom(
                    invocation.ArgumentList,
                    core,
                    expression,
                    invokedMember,
                    inner);

            return true;
        }

        if (core is MemberAccessExpressionSyntax memberAccess
            && !LineCommentAfterDot(memberAccess))
        {
            inner
                = memberAccess.Expression;

            segment
                = SegmentFrom(
                    argumentList: null,
                    core: core,
                    expression: expression,
                    memberAccess: memberAccess,
                    receiver: inner);

            return true;
        }

        segment
            = default;

        inner
            = null!;

        return false;
    }

    // The link under the indexes and `!` that follow it: `o.Items[i]!` has the core
    // `o.Items`. The postfixes are built only once the core proves to be a link, since an
    // element access that is a receiver (`_arr[0].Length`) builds its own brackets.
    private static ExpressionSyntax CoreOf(
        ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ElementAccessExpressionSyntax elementAccess:
                {
                    expression
                        = elementAccess.Expression;

                    continue;
                }
                case PostfixUnaryExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.SuppressNullableWarningExpression,
                    } suppression:
                {
                    expression
                        = suppression.Operand;

                    continue;
                }
                default:
                {
                    return expression;
                }
            }
        }
    }

    // A `//` comment after a dot ends its line, which a text segment cannot do; such a link
    // is left to MemberAccessVisitor, which lays it out token by token.
    private static bool LineCommentAfterDot(
        MemberAccessExpressionSyntax memberAccess)
        => CommentVisitor.HasSameLineTrailingLineComment(
            memberAccess.OperatorToken);

    private static ChainSegment SegmentFrom(
        ArgumentListSyntax? argumentList,
        ExpressionSyntax core,
        ExpressionSyntax expression,
        MemberAccessExpressionSyntax memberAccess,
        ExpressionSyntax receiver)
    {
        var chops
            = ReceiverClassifier.ReceiverChops(receiver);

        var postfixes
            = PostfixesOf(
                chops,
                core,
                expression);

        return new(
            ArgumentList: argumentList,
            Chops: chops,
            // The indexes as an unbroken link writes them, for a chopping link that a
            // single call on an atom keeps on its receiver's line.
            InlinePostfixes: chops
                ? PostfixesOf(
                    afterChoppedLink: false,
                    core,
                    expression)
                : postfixes,
            LeadingComment: CommentVisitor.BuildLeading(
                memberAccess.OperatorToken),
            // A link's type arguments stay on its line, however long.
            NameText: SimpleNameRendering.TextWithoutTrivia(memberAccess.Name),
            OperatorText: DotText(memberAccess.OperatorToken),
            Postfixes: postfixes,
            TrailingComment: CommentVisitor.BuildTrailing(
                expression.GetLastToken()));
    }

    // The indexes and `!` between `core` and the segment's end, innermost first. The cast
    // throws rather than loops should CoreOf and this walk ever disagree.
    private static Doc PostfixesOf(
        bool afterChoppedLink,
        ExpressionSyntax core,
        ExpressionSyntax expression)
    {
        if (expression == core)
        {
            return DocEmpty.Instance;
        }

        List<Doc> docList
            = new();

        while (expression != core)
        {
            if (expression is ElementAccessExpressionSyntax elementAccess)
            {
                docList.Add(
                    afterChoppedLink
                        ? ElementAccessVisitor.BuildBracketsAfterChoppedLink(
                            elementAccess.ArgumentList)
                        : ElementAccessVisitor.BuildBrackets(
                            elementAccess.ArgumentList));

                expression
                    = elementAccess.Expression;
            }
            else
            {
                var suppression
                    = (PostfixUnaryExpressionSyntax)expression;

                docList.Add(
                    new DocText(
                        suppression
                            .OperatorToken
                            .Text));

                expression
                    = suppression.Operand;
            }
        }

        docList.Reverse();

        return new DocConcat(docList);
    }

    // A segment is text, so the block comments after its dot (`./* why */ Name`) must be
    // carried in the text.
    private static string DotText(
        SyntaxToken dot)
        => $"{dot.Text}{CommentVisitor.InlineBlockCommentsAfter(dot)}";

    private static bool AnySegmentChops(
        List<ChainSegment> segments)
    {
        foreach (var segment in segments)
        {
            if (segment.Chops)
            {
                return true;
            }
        }

        return false;
    }

    private static DocConcat BuildChain(
        ChainLayout chainLayout,
        bool linksChop)
    {
        List<Doc> docList
            = new(
                chainLayout
                    .Segments
                    .Count
                    + 1)
            {
                chainLayout.Receiver,
            };

        foreach (var segment in chainLayout.Segments)
        {
            docList.Add(
                linksChop && segment.Chops
                    ? BuildChoppingSegment(segment)
                    : BuildInlineSegment(segment));
        }

        return new DocConcat(docList);
    }

    private static DocConcat BuildChoppingSegment(
        ChainSegment chainSegment)
        // The argument list takes the dot indent as a per-line prefix so a chopped argument
        // lands a full level past this segment's `.Method(`.
        => new DocConcat(
            [
                DocLine.Hard,
                chainSegment.LeadingComment,
                LinkText(
                    ChainDotIndentText,
                    chainSegment),
                LinkArguments(
                    ChainDotIndentText,
                    chainSegment),
                chainSegment.Postfixes,
                chainSegment.TrailingComment,
            ]);

    private static DocConcat BuildInlineSegment(
        ChainSegment chainSegment)
        // The segment did not break, so its argument list chops at the ordinary indent.
        => new DocConcat(
            [
                chainSegment.LeadingComment,
                LinkText(
                    "",
                    chainSegment),
                LinkArguments(
                    "",
                    chainSegment),
                chainSegment.InlinePostfixes,
                chainSegment.TrailingComment,
            ]);

    private static Doc LinkArguments(
        string prefix,
        ChainSegment chainSegment)
        => chainSegment.ArgumentList is null
        ? DocEmpty.Instance
        : ArgumentListVisitor.Build(
            chainSegment.ArgumentList,
            prefix);

    // The receiver and `.Name(`, which a single call's line holds whether its arguments
    // chop or not; null for a call with none, whose `()` and what follows decide.
    private static DocConcat? HeadOf(
        ChainLayout chainLayout)
        => chainLayout
            .Segments[0]
            .ArgumentList is
        {
            Arguments.Count: > 0,
        } argumentList
        ? new DocConcat(
            [
                chainLayout.Receiver,
                LinkText(
                    "",
                    chainLayout.Segments[0]),
                new DocText(
                    argumentList
                        .OpenParenToken
                        .Text),
            ])
        : null;

    private static DocText LinkText(
        string prefix,
        ChainSegment chainSegment)
        => new($"{prefix}{chainSegment.OperatorText}{chainSegment.NameText}");

    private readonly record struct ChainLayout(
        bool KeepsLinkWhenItFits,
        Doc Receiver,
        IReadOnlyList<ChainSegment> Segments);

    private readonly record struct ChainSegment(
        ArgumentListSyntax? ArgumentList,
        bool Chops,
        Doc InlinePostfixes,
        Doc LeadingComment,
        string NameText,
        string OperatorText,
        Doc Postfixes,
        Doc TrailingComment);
}
