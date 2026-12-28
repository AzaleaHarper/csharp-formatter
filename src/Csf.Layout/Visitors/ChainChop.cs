using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out a member-access chain (spec § 4): a link whose receiver is a value starts a
/// line of its own, one level in from the receiver; a link whose receiver is a type or a
/// namespace stays on its receiver's line, as <see cref="ReceiverClassifier"/> decides. A
/// single link that makes an atom with its receiver (<c>o.Id</c>, <c>o.Reset()</c>,
/// <c>Defaults.Scheme</c>, spec § 3) leaves it only past 80 columns, and a single call on an
/// atom or a type (<c>_orders.Add(order)</c>) only where <c>receiver.Name(</c> passes them;
/// a single member link on a receiver with parts leaves it only when the receiver breaks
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
    // The dot indent is literal text, the spaces of one level (spec § 2; two in a view,
    // § 13), not a DocIndent, so that DocShape.LastLineIndent reads it as one level at the
    // start of a line.
    internal static string ChainDotIndentText
        => SemanticContext.IsInView
        ? "  "
        : "    ";

    // The link under the indexes and `!` that follow it: `o.Items[i]!` has the core
    // `o.Items`. The postfixes are built only once the core proves to be a link, since an
    // element access that is a receiver (`_arr[0].Length`) builds its own brackets.
    internal static ExpressionSyntax CoreOf(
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
    /// A link as text: its operator, the block comments written after that
    /// (<c>./* why */ Name</c>), which text must carry, and its name, whose type arguments
    /// stay on the link's line, however long.
    /// </summary>
    internal static string LinkText(
        string operatorText,
        SyntaxToken operatorToken,
        SimpleNameSyntax name)
        => string.Concat(
            operatorText,
            CommentVisitor.InlineBlockCommentsAfter(operatorToken),
            SimpleNameRendering.TextWithoutTrivia(name));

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

        var chopped
            = BuildChain(
                chainLayout,
                linksChop: true);

        return chainLayout.Escape switch
        {
            // A single call on an atom or a type keeps its link on the receiver's line while
            // `receiver.Name(` fits in 80 columns; a call with no arguments that makes no atom
            // with it (`typeof(Order).GetName()`), while its whole line fits or the link on a
            // line of its own would not help.
            LinkEscape.WhileTheHeadFits => new DocFirstFit(
                Fallback: chopped,
                Head: HeadOf(chainLayout),
                Preferred: BuildChain(
                    chainLayout,
                    linksChop: false)),
            // A single link that makes an atom with its receiver (`o.Id`, `Defaults.Scheme`,
            // `o.Reset()`) stays on the receiver's line while that line fits in 80 columns,
            // what follows included; past it the link takes a line of its own as a chain's
            // does, however long that line still is (spec § 3).
            LinkEscape.WhileTheLineFits => AtomJoin.WhileItFits(
                joined: BuildChain(
                    chainLayout,
                    linksChop: false),
                asAnyOther: chopped),
            _ => chopped,
        };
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

            // A dotted name of a type or a namespace (`System.Console`) is one name, the
            // receiver of the link after it (spec § 4).
            if (inner is MemberAccessExpressionSyntax
                && ReceiverClassifier.ReceiverIsType(inner))
            {
                break;
            }
        }

        if (segments.Count == 0)
        {
            return null;
        }

        var isAnAtomLink
            = segments.Count == 1
            && Atoms.IsAtom(root);

        // An atom link the width cannot judge (a comment in it, a token spanning lines) stays
        // whole, as does a dotted name of a type or a namespace (`System.Console`), which is
        // one name (spec § 4).
        if (isAnAtomLink
            && (segments[0].LeadingComment is not DocEmpty
                || !AtomJoin.WidthJudges(root)
                || ReceiverClassifier.ReceiverIsType(root)))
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

        // A single call on a type (`Helper.Create(a, b)`) keeps its link on the type's line as
        // a call on an atom does, while `Helper.Create(` fits in 80 columns (spec § 4).
        var isACallOnAType
            = segments.Count == 1
            && !segments[0].Chops
            && segments[0].ArgumentList is
            {
                Arguments.Count: > 0,
            }
            && segments[0].LeadingComment is DocEmpty;

        if (!isAnAtomLink
            && !isACallOnAType
            && !AnySegmentChops(segments))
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
        if (!isAnAtomLink
            && segments.Count == 1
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
            Escape: isAnAtomLink
                ? LinkEscape.WhileTheLineFits
                : isACallOnAType
                    || segments.Count == 1
                        && KeepsASingleCallOnItsLine(expressionSyntax)
                        && segments[0].LeadingComment is DocEmpty
                    ? LinkEscape.WhileTheHeadFits
                    : LinkEscape.None,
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
        return new(
            ArgumentList: argumentList,
            Chops: ReceiverClassifier.ReceiverChops(receiver),
            Expression: expression,
            // The indexes as an unbroken link writes them, as one an escape keeps on its
            // receiver's line writes them (whole, the link moving first), and as one on a
            // line of its own writes them.
            InlinePostfixes: PostfixesOf(
                ElementAccessVisitor.BuildBrackets,
                core,
                expression),
            JoinedPostfixes: PostfixesOf(
                ElementAccessVisitor.BuildBracketsWhole,
                core,
                expression),
            LeadingComment: CommentVisitor.BuildLeading(
                memberAccess.OperatorToken),
            Postfixes: PostfixesOf(
                ElementAccessVisitor.BuildBracketsAfterChoppedLink,
                core,
                expression),
            Text: LinkText(
                memberAccess
                    .OperatorToken
                    .Text,
                memberAccess.OperatorToken,
                memberAccess.Name),
            TrailingComment: CommentVisitor.BuildTrailing(
                expression.GetLastToken()));
    }

    // The indexes and `!` between `core` and the segment's end, innermost first. The cast
    // throws rather than loops should CoreOf and this walk ever disagree.
    private static Doc PostfixesOf(
        Func<BracketedArgumentListSyntax, Doc> brackets,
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
                    brackets(elementAccess.ArgumentList));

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

        // A link kept on its receiver's line while it fits takes its own line in the broken
        // form, below a type too; until then its indexes stay whole, so it moves first. In a
        // chain that chops, the link on a type does the same.
        foreach (var segment in chainLayout.Segments)
        {
            docList.Add(
                linksChop
                    && (segment.Chops
                        || chainLayout.Escape is not LinkEscape.None)
                    ? BuildChoppingSegment(segment)
                    : linksChop
                        ? BuildLinkOnATypeWhileItFits(segment)
                        : BuildInlineSegment(
                            segment,
                            chainLayout.Escape is LinkEscape.None
                                ? segment.InlinePostfixes
                                : segment.JoinedPostfixes));
        }

        return new DocConcat(docList);
    }

    // The link on a type that starts a chain that chops (`Substitute.For<IStore>()`,
    // `string.Join(`) stays on the type's line as a single link on a type does (spec § 4): a
    // call with arguments while `.Name(` fits, any other link while its line fits; past it,
    // the link takes a line of its own as the links after it do. A comment in it keeps it.
    private static Doc BuildLinkOnATypeWhileItFits(
        ChainSegment chainSegment)
    {
        if (chainSegment.LeadingComment is not DocEmpty
            || !AtomJoin.WidthJudges(chainSegment.Expression))
        {
            return BuildInlineSegment(
                chainSegment,
                chainSegment.InlinePostfixes);
        }

        var inline
            = BuildInlineSegment(
                chainSegment,
                chainSegment.JoinedPostfixes);

        var chopping
            = BuildChoppingSegment(chainSegment);

        return chainSegment.ArgumentList is
        {
            Arguments.Count: > 0,
        } argumentList
            ? new DocFirstFit(
                Fallback: chopping,
                Head: new DocConcat(
                    [
                        new DocText(chainSegment.Text),
                        new DocText(
                            argumentList
                                .OpenParenToken
                                .Text),
                    ]),
                Preferred: inline)
            : AtomJoin.WhileItFits(
                inline,
                asAnyOther: chopping);
    }

    private static DocConcat BuildInlineSegment(
        ChainSegment chainSegment,
        Doc postfixes)
        // The segment did not break, so its argument list chops at the ordinary indent.
        => new DocConcat(
            [
                chainSegment.LeadingComment,
                new DocText(chainSegment.Text),
                LinkArguments(
                    chainSegment,
                    ""),
                postfixes,
                chainSegment.TrailingComment,
            ]);

    private static DocConcat BuildChoppingSegment(
        ChainSegment chainSegment)
        // The argument list takes the dot indent as a per-line prefix so a chopped argument
        // lands a full level past this segment's `.Method(`.
        => new DocConcat(
            [
                DocLine.Hard,
                chainSegment.LeadingComment,
                new DocText($"{ChainDotIndentText}{chainSegment.Text}"),
                LinkArguments(
                    chainSegment,
                    ChainDotIndentText),
                chainSegment.Postfixes,
                chainSegment.TrailingComment,
            ]);

    private static Doc LinkArguments(
        ChainSegment chainSegment,
        string prefix)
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
                new DocText(
                    chainLayout
                        .Segments[0]
                        .Text),
                new DocText(
                    argumentList
                        .OpenParenToken
                        .Text),
            ])
        : null;

    private readonly record struct ChainLayout(
        LinkEscape Escape,
        Doc Receiver,
        IReadOnlyList<ChainSegment> Segments);

    private readonly record struct ChainSegment(
        ArgumentListSyntax? ArgumentList,
        bool Chops,
        ExpressionSyntax Expression,
        Doc InlinePostfixes,
        Doc JoinedPostfixes,
        Doc LeadingComment,
        Doc Postfixes,
        string Text,
        Doc TrailingComment);

    // How a single link leaves its receiver's line: by the width of `receiver.Name(`, by the
    // width of the whole line, or, for a chain that chops, by its shape alone.
    private enum LinkEscape
    {
        None,
        WhileTheHeadFits,
        WhileTheLineFits,
    }
}
