using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The shared method-/member-access chain-chop layout (spec § 4.4). A "chain" is a
/// contiguous run of <c>.</c> member-access operators — each link is either a bare
/// property/field access (<c>.Name</c>) or an invocation (<c>.Method(args)</c>). When
/// the chain has 2 or more <c>.</c> operators it chops: the receiver stays on the
/// opening line and every <c>.accessor</c> goes on its own continuation line, the dot
/// at a flat <see cref="ChainDotIndent"/>-space indent past the receiver.
/// </summary>
/// <remarks>
/// The chain root is whichever syntax node sits at the top of the spine — an
/// <see cref="InvocationExpressionSyntax"/> when the chain ends in a call, a
/// <see cref="MemberAccessExpressionSyntax"/> when it ends in a bare property access
/// (<c>expected.ww.ww.ww</c>). Both <see cref="InvocationVisitor"/> and
/// <see cref="MemberAccessVisitor"/> route through <see cref="TryBuild"/>, so a pure
/// property chain and a fluent-call chain chop to the identical shape.
///
/// <para>
/// Only <see cref="MemberAccessExpressionSyntax"/> (dotted <em>expressions</em>) and
/// the invocations wrapping them count as chain links. A
/// <see cref="QualifiedNameSyntax"/> in type position (<c>System.Collections.List</c>
/// used as a type) is a <see cref="NameSyntax"/>, not an expression, so it never
/// reaches an expression visitor and never chops. The one exception — a
/// <c>new Qualified.Type()</c> receiver whose qualified-name dots fold into the chain
/// — is handled by <see cref="SplitQualifiedObjectCreation"/>.
/// </para>
///
/// <para>
/// <c>?.</c>-chains shape as a <see cref="ConditionalAccessExpressionSyntax"/> at the
/// chain top and render via <see cref="ConditionalAccessVisitor"/>; they are out of
/// scope here.
/// </para>
/// </remarks>
internal static class ChainChop
{
    // Chained dots sit a flat one level (+4) past the receiver line, so every
    // indentation column is a whole multiple of 4 (indent-guide friendly). At
    // indent level X the receiver line sits at column X*4 and each chain
    // segment's dot sits at column X*4+4.
    private const int ChainDotIndent = 4;

    private static readonly string ChainDotIndentText = new(' ', ChainDotIndent);

    /// <summary>
    /// Builds the chopped chain layout for <paramref name="expression"/> when it is the
    /// root of a chain of 2 or more <c>.</c> operators; returns null otherwise so the
    /// caller renders its inline form. <paramref name="expression"/> is the chain root,
    /// which is either an <see cref="InvocationExpressionSyntax"/> or a
    /// <see cref="MemberAccessExpressionSyntax"/>.
    /// </summary>
    public static Doc? TryBuild(ExpressionSyntax expression)
        => TryFlattenChain(expression) is { } chainLayout ? BuildChain(chainLayout) : null;

    private static DocConcat BuildChain(ChainLayout chainLayout)
    {
        // Receiver on its own line; every subsequent segment hard-breaks and
        // emits ChainDotIndent literal spaces before the dot — see
        // BuildChainSegment for the outdented-dot positioning. Each segment
        // is `<dot><name><arglist>`; the inner argument list still chops if
        // >= 1 argument, with its own +1 indent stacked on top.
        var docList = new List<Doc>(chainLayout.Segments.Count + 1)
        {
            chainLayout.Receiver,
        };
        foreach (var segment in chainLayout.Segments)
        {
            docList.Add(BuildChainSegment(segment));
        }
        return new DocConcat(docList);
    }

    private static DocConcat BuildChainSegment(ChainSegment chainSegment)
        // The renderer reapplies the surrounding indent on the hard line; the
        // ChainDotIndent spaces stack on top of that as literal text. A segment with
        // no argument list (a bare `.Name` — a pure property/field chain link, or part
        // of a split qualified type name) renders just the dotted name. The argument
        // list is built with ChainDotIndentText as a per-line prefix so a wrapped
        // argument lands a full +1 indent past this segment's `.Method(`.
        // A `//` comment stranded before this segment's dot (`.Foo() // note\n.Bar()`)
        // is parked in the dot token's leading trivia — emit it on its own line(s)
        // above the segment so it survives the round-trip.
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                chainSegment.LeadingComment,
                new DocText($"{ChainDotIndentText}{chainSegment.OperatorText}{chainSegment.NameText}"),
                chainSegment.ArgumentList is null
                    ? DocEmpty.Instance
                    : ArgumentListVisitor.Build(chainSegment.ArgumentList, ChainDotIndentText),
            ]);

    /// <summary>
    /// Walks the left-spine of <paramref name="root"/>, collecting chain segments. The
    /// spine alternates / interleaves <see cref="InvocationExpressionSyntax"/> (a
    /// <c>.Method(args)</c> link) and bare <see cref="MemberAccessExpressionSyntax"/>
    /// (a <c>.Name</c> property/field link). Returns null when the chain has fewer than
    /// 2 <c>.</c> operators; otherwise returns the receiver + ordered segment list. A
    /// chain segment is a <c>.Name</c> / <c>.Name(...)</c> tail; the receiver is
    /// everything to the LEFT of the leftmost dot in the chain.
    /// <para>
    /// When the chain's innermost receiver is an object creation with a qualified type
    /// name (<c>new Text.StringBuilder()</c>), each dot inside that qualified name
    /// counts as a chain link too — the chain becomes <c>new Text</c> /
    /// <c>.StringBuilder()</c> / <c>.ToString()</c>.
    /// </para>
    /// </summary>
    private static ChainLayout? TryFlattenChain(ExpressionSyntax root)
    {
        var segments = new List<ChainSegment>();
        ExpressionSyntax current = root;
        while (TryExtractSegment(current, out var segment, out var inner))
        {
            segments.Add(segment);
            current = inner;
        }

        // The innermost receiver may itself be `new Qualified.Type(args)`, whose
        // qualified-name dots count as chain links too.
        var receiver = SplitQualifiedObjectCreation(current, segments)
            ?? new Lazy<Doc>(() => ExpressionVisitor.Build(current));
        if (segments.Count < 2)
        {
            return null;
        }
        segments.Reverse();
        return new ChainLayout(receiver.Value, segments);
    }

    /// <summary>
    /// Peels one chain link off the top of <paramref name="expression"/>: a
    /// <c>.Method(args)</c> invocation link or a bare <c>.Name</c> member-access link.
    /// We do NOT match <c>?.</c> here — a <c>?.</c>-chain's outer node is a
    /// <see cref="ConditionalAccessExpressionSyntax"/>, so this detector never sees it.
    /// </summary>
    private static bool TryExtractSegment(
        ExpressionSyntax expression,
        out ChainSegment segment,
        out ExpressionSyntax inner)
    {
        // `receiver.Name(args)` — an invocation link; segment is `.Name(args)`.
        if (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax invokedMember } invocation)
        {
            segment = SegmentFrom(invokedMember, invocation.ArgumentList);
            inner = invokedMember.Expression;
            return true;
        }
        // `receiver.Name` — a bare property/field link; segment is `.Name`.
        if (expression is MemberAccessExpressionSyntax memberAccess)
        {
            segment = SegmentFrom(memberAccess, argumentList: null);
            inner = memberAccess.Expression;
            return true;
        }
        segment = default!;
        inner = null!;
        return false;
    }

    private static ChainSegment SegmentFrom(MemberAccessExpressionSyntax memberAccess, ArgumentListSyntax? argumentList)
        => new(
            ArgumentList: argumentList,
            LeadingComment: CommentVisitor.BuildLeading(memberAccess.OperatorToken),
            NameText: memberAccess.Name.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim(),
            OperatorText: memberAccess.OperatorToken.Text);

    /// <summary>
    /// When <paramref name="current"/> is <c>new Qualified.Type(args)</c>, splits the
    /// qualified type name's dots into extra chain segments (appended to
    /// <paramref name="segments"/>) and returns a lazy bare <c>new &lt;leftmost&gt;</c>
    /// receiver. Returns null when <paramref name="current"/> is not a qualified-type
    /// object creation, so the caller builds the receiver itself — and never recurses
    /// back through <see cref="ExpressionVisitor"/> until after the chain-length check.
    /// </summary>
    private static Lazy<Doc>? SplitQualifiedObjectCreation(ExpressionSyntax current, List<ChainSegment> segments)
    {
        if (current is not ObjectCreationExpressionSyntax { Type: QualifiedNameSyntax qualifiedName } creation)
        {
            return null;
        }
        // The rightmost name component carries the object-creation's argument list;
        // each intermediate component is a bare `.Name` segment; the leftmost stays
        // with the `new` keyword as the receiver.
        segments.Add(new ChainSegment(
            ArgumentList: creation.ArgumentList,
            LeadingComment: CommentVisitor.BuildLeading(qualifiedName.DotToken),
            NameText: qualifiedName.Right.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim(),
            OperatorText: qualifiedName.DotToken.Text));
        var leftName = qualifiedName.Left;
        while (leftName is QualifiedNameSyntax innerQualified)
        {
            segments.Add(new ChainSegment(
                ArgumentList: null,
                LeadingComment: CommentVisitor.BuildLeading(innerQualified.DotToken),
                NameText: innerQualified.Right.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim(),
                OperatorText: innerQualified.DotToken.Text));
            leftName = innerQualified.Left;
        }
        var receiverText = $"new {leftName.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim()}";
        return new Lazy<Doc>(() => new DocText(receiverText));
    }

    private readonly record struct ChainLayout(Doc Receiver, IReadOnlyList<ChainSegment> Segments);

    private readonly record struct ChainSegment(
        ArgumentListSyntax? ArgumentList,
        Doc LeadingComment,
        string NameText,
        string OperatorText);
}
