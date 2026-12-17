using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out a member-access chain (spec § 4): a link whose receiver is a value starts a
/// line of its own, one level in from the receiver; a link whose receiver is a type or a
/// namespace stays on its receiver's line, as <see cref="ReceiverClassifier"/> decides. A
/// single link with no argument list is an atom (spec § 3) and never leaves its receiver.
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

        return TryFlattenChain(
            expression) is { } chainLayout
            ? BuildChain(
                chainLayout)
            : null;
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
            segments
                .Add(
                    segment);

            expressionSyntax
                = inner;
        }

        // A single link with no argument list is an atom (spec § 3), whatever its receiver.
        if (segments.Count == 0
            || segments.Count == 1
                && segments[0].ArgumentList is null)
        {
            return null;
        }

        // The trailing comment of the chain's own last token belongs to the caller, which
        // splices it after its own separator; emitted here too it printed twice.
        segments[0]
            = segments[0] with
            {
                TrailingComment = DocEmpty.Instance,
            };

        if (!AnySegmentChops(
            segments))
        {
            return null;
        }

        segments
            .Reverse();

        // The receiver is built only once the chain is known to chop: the caller's inline
        // form builds it itself otherwise.
        return new ChainLayout(
            ExpressionVisitor
                .Build(
                    expressionSyntax),
            segments);
    }

    private static bool TryExtractSegment(
        ExpressionSyntax expression,
        out ExpressionSyntax inner,
        out ChainSegment segment)
    {
        var core
            = CoreOf(
                expression);

        if (core is InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax invokedMember
            } invocation
                && !LineCommentAfterDot(
                    invokedMember))
        {
            inner
                = invokedMember
                    .Expression;

            segment
                = SegmentFrom(
                    invocation
                        .ArgumentList,
                    core,
                    expression,
                    invokedMember,
                    inner);

            return true;
        }

        if (core is MemberAccessExpressionSyntax memberAccess
            && !LineCommentAfterDot(
                memberAccess))
        {
            inner
                = memberAccess
                    .Expression;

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
                        = elementAccess
                            .Expression;

                    continue;
                }
                case PostfixUnaryExpressionSyntax
                {
                    RawKind: (int)SyntaxKind.SuppressNullableWarningExpression
                } suppression:
                {
                    expression
                        = suppression
                            .Operand;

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
        => CommentVisitor
            .HasSameLineTrailingLineComment(
                memberAccess
                    .OperatorToken);

    private static ChainSegment SegmentFrom(
        ArgumentListSyntax? argumentList,
        ExpressionSyntax core,
        ExpressionSyntax expression,
        MemberAccessExpressionSyntax memberAccess,
        ExpressionSyntax receiver)
    {
        var chops
            = ReceiverClassifier
                .ReceiverChops(
                    receiver);

        return new(
            ArgumentList: argumentList,
            Chops: chops,
            LeadingComment: CommentVisitor
                .BuildLeading(
                    memberAccess
                        .OperatorToken),
            // A link's type arguments stay on its line, however long.
            NameText: SimpleNameRendering
                .TextWithoutTrivia(
                    memberAccess
                        .Name),
            OperatorText: DotText(
                memberAccess
                    .OperatorToken),
            Postfixes: PostfixesOf(
                chops,
                core,
                expression),
            TrailingComment: CommentVisitor
                .BuildTrailing(
                    expression
                        .GetLastToken()));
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
                docList
                    .Add(
                        afterChoppedLink
                            ? ElementAccessVisitor
                                .BuildBracketsAfterChoppedLink(
                                    elementAccess
                                        .ArgumentList)
                            : ElementAccessVisitor
                                .BuildBrackets(
                                    elementAccess
                                        .ArgumentList));

                expression
                    = elementAccess
                        .Expression;
            }
            else
            {
                var suppression
                    = (PostfixUnaryExpressionSyntax)expression;

                docList
                    .Add(
                        new DocText(
                            suppression
                                .OperatorToken
                                .Text));

                expression
                    = suppression
                        .Operand;
            }
        }

        docList
            .Reverse();

        return new DocConcat(
            docList);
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
            if (segment
                .Chops)
            {
                return true;
            }
        }

        return false;
    }

    private static DocConcat BuildChain(
        ChainLayout chainLayout)
    {
        List<Doc> docList
            = new(
                chainLayout.Segments.Count + 1)
            {
                chainLayout
                    .Receiver,
            };

        foreach (var segment in chainLayout
            .Segments)
        {
            docList
                .Add(
                    BuildChainSegment(
                        segment));
        }

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildChainSegment(
        ChainSegment chainSegment)
        => chainSegment
            .Chops
            ? BuildChoppingSegment(
                chainSegment)
            : BuildInlineSegment(
                chainSegment);

    private static DocConcat BuildChoppingSegment(
        ChainSegment chainSegment)
        // The argument list takes the dot indent as a per-line prefix so a chopped argument
        // lands a full level past this segment's `.Method(`.
        => new DocConcat(
            [
                DocLine.Hard,
                chainSegment
                    .LeadingComment,
                LinkText(
                    ChainDotIndentText,
                    chainSegment),
                LinkArguments(
                    ChainDotIndentText,
                    chainSegment),
                chainSegment
                    .Postfixes,
                chainSegment
                    .TrailingComment,
            ]);

    private static DocConcat BuildInlineSegment(
        ChainSegment chainSegment)
        // The segment did not break, so its argument list chops at the ordinary indent.
        => new DocConcat(
            [
                chainSegment
                    .LeadingComment,
                LinkText(
                    "",
                    chainSegment),
                LinkArguments(
                    "",
                    chainSegment),
                chainSegment
                    .Postfixes,
                chainSegment
                    .TrailingComment,
            ]);

    private static DocText LinkText(
        string prefix,
        ChainSegment chainSegment)
        => new(
            $"{prefix}{chainSegment.OperatorText}{chainSegment.NameText}");

    private static Doc LinkArguments(
        string prefix,
        ChainSegment chainSegment)
        => chainSegment
            .ArgumentList is null
            ? DocEmpty.Instance
            : ArgumentListVisitor
                .Build(
                    chainSegment
                        .ArgumentList,
                    prefix);

    private readonly record struct ChainLayout(
        Doc Receiver,
        IReadOnlyList<ChainSegment> Segments);

    private readonly record struct ChainSegment(
        ArgumentListSyntax? ArgumentList,
        bool Chops,
        Doc LeadingComment,
        string NameText,
        string OperatorText,
        Doc Postfixes,
        Doc TrailingComment);
}
