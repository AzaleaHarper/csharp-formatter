using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Lays out a member-access chain (spec § 4): two or more links break one per line, one
/// level in from the receiver; a single link breaks when its receiver is a value and
/// stays on the line when it is a type, as <see cref="ReceiverClassifier"/> decides.
/// </summary>
/// <remarks>
/// <see cref="InvocationVisitor"/> and <see cref="MemberAccessVisitor"/> both route
/// through <see cref="TryBuild"/>, so a property chain and a fluent-call chain take the
/// same shape. A <c>?.</c> chain is a <see cref="ConditionalAccessExpressionSyntax"/> and
/// belongs to <see cref="ConditionalAccessVisitor"/>. A qualified type name is a
/// <see cref="NameSyntax"/>, never an expression, so its dots are links only where
/// <see cref="SplitQualifiedObjectCreation"/> folds a <c>new Qualified.Type()</c> receiver
/// into the chain.
/// </remarks>
internal static class ChainChop
{
    // The dot indent is literal text in the file's indent unit, not a DocIndent, so that
    // DocShape.LastLineIndent reads it as one level at the start of a line.
    private static string ChainDotIndentText
        => SemanticContext.IndentUnit;

    /// <summary>
    /// Counts the <c>.</c> links of the chain rooted at <paramref name="expression"/>,
    /// whether or not they chop; 0 when it is not a chain.
    /// </summary>
    public static int LinkCount(
        ExpressionSyntax expression)
    {
        var linkCount
            = 0;

        var expressionSyntax
            = expression;

        while (TryExtractSegment(
            expressionSyntax,
            out var inner,
            out _))
        {
            linkCount++;

            expressionSyntax
                = inner;
        }

        return linkCount;
    }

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

        var receiver
            = SplitQualifiedObjectCreation(
                expressionSyntax,
                segments)
                ?? new Lazy<Doc>(
                    () => ExpressionVisitor
                        .Build(
                            expressionSyntax));

        if (segments.Count == 0)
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

        ApplyChainLengthGate(
            segments);

        if (!AnySegmentChops(
            segments))
        {
            return null;
        }

        segments
            .Reverse();

        return new ChainLayout(
            receiver
                .Value,
            segments);
    }

    private static bool TryExtractSegment(
        ExpressionSyntax expression,
        out ExpressionSyntax inner,
        out ChainSegment segment)
    {
        if (expression is InvocationExpressionSyntax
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
                    invokedMember,
                    inner);

            return true;
        }

        if (expression is MemberAccessExpressionSyntax memberAccess
            && !LineCommentAfterDot(
                memberAccess))
        {
            inner
                = memberAccess
                    .Expression;

            segment
                = SegmentFrom(
                    argumentList: null,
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
        => CommentVisitor
            .HasSameLineTrailingLineComment(
                memberAccess
                    .OperatorToken);

    private static ChainSegment SegmentFrom(
        ArgumentListSyntax? argumentList,
        MemberAccessExpressionSyntax memberAccess,
        ExpressionSyntax receiver)
        => new(
            ArgumentList: argumentList,
            // A static call with arguments breaks after the type as a chain does; an
            // argument-free one is an atom and stays on the line (spec § 3).
            Chops: ReceiverClassifier
                .ReceiverChops(
                    receiver)
                || argumentList is
                {
                    Arguments.Count: > 0
                },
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
            TrailingComment: CommentVisitor
                .BuildTrailing(
                    argumentList is null
                        ? memberAccess
                            .Name
                            .GetLastToken()
                        : argumentList
                            .CloseParenToken));

    // A segment is text, so the block comments after its dot (`./* why */ Name`) must be
    // carried in the text.
    private static string DotText(
        SyntaxToken dot)
        => $"{dot.Text}{CommentVisitor.InlineBlockCommentsAfter(dot)}";

    // Returns a lazy receiver so the chain-length check runs before any recursion back
    // through ExpressionVisitor.
    private static Lazy<Doc>? SplitQualifiedObjectCreation(
        ExpressionSyntax current,
        List<ChainSegment> segments)
    {
        if (current is not ObjectCreationExpressionSyntax
            {
                Type: QualifiedNameSyntax qualifiedName
            } creation)
        {
            return null;
        }

        segments
            .Add(
                QualifiedNameSegment(
                    creation
                        .ArgumentList,
                    qualifiedName));

        var nameSyntax
            = qualifiedName
                .Left;

        while (nameSyntax is QualifiedNameSyntax innerQualified)
        {
            segments
                .Add(
                    QualifiedNameSegment(
                        null,
                        innerQualified));

            nameSyntax
                = innerQualified
                    .Left;
        }

        var receiverText
            = $"new {NormalizedText.FlatText(nameSyntax)}";

        return new Lazy<Doc>(
            () => new DocText(
                receiverText));
    }

    // Chops is left false: a `new Qualified.Type()` chain always has two or more segments,
    // so the chain-length gate promotes every one.
    private static ChainSegment QualifiedNameSegment(
        ArgumentListSyntax? argumentList,
        QualifiedNameSyntax qualified)
        => new(
            ArgumentList: argumentList,
            Chops: false,
            LeadingComment: CommentVisitor
                .BuildLeading(
                    qualified
                        .DotToken),
            NameText: SimpleNameRendering
                .TextWithoutTrivia(
                    qualified
                        .Right),
            OperatorText: qualified
                .DotToken
                .Text,
            TrailingComment: DocEmpty.Instance);

    // Two or more links chop every link, the type-receiver exception surviving only for a
    // single link (spec § 4).
    private static void ApplyChainLengthGate(
        List<ChainSegment> segments)
    {
        if (segments.Count < 2)
        {
            return;
        }

        for (
            var index = 0;
            index < segments.Count;
            index++)
        {
            segments[index]
                = segments[index] with
                {
                    Chops = true
                };
        }
    }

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
        Doc TrailingComment);
}
