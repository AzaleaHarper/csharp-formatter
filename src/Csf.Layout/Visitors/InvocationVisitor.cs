using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an invocation expression: <c>receiver(args)</c>,
/// <c>obj.Method(args)</c>. Spec § 4.3 (chop_always argument list when ≥ 1
/// argument), § 4.4 (method-chain of 2+ calls chops with outdented dots —
/// the chain root is detected here, since the chain top is an
/// <see cref="InvocationExpressionSyntax"/> for <c>.</c>-chains).
/// </summary>
/// <remarks>
/// Plan 2 / Task 17. Chain detection walks the left-spine of alternating
/// <see cref="InvocationExpressionSyntax"/> ↔ <see cref="MemberAccessExpressionSyntax"/>
/// nodes. Two or more invocations triggers chain-chop layout: the receiver on
/// the first line, then each <c>.Method(args)</c> segment on its own line with
/// the dot 3 literal spaces in (so the dot visually hangs one column left of a
/// full +1 indent — spec § 4.4). The argument list of every segment goes
/// through <see cref="ArgumentListVisitor"/>, which chops independently per
/// § 4.3.
///
/// Single-call invocations skip chain detection entirely and render as
/// <c>[receiver][argument-list]</c>.
///
/// <para>
/// <c>?.</c>-chains (<c>obj?.A().B()</c>) are NOT detected here because Roslyn
/// shapes them as a <see cref="ConditionalAccessExpressionSyntax"/> at the top
/// of the chain, with the invocations buried inside the WhenNotNull branch.
/// They render via <see cref="ConditionalAccessVisitor"/> inline today; the
/// outdented-dot chop variant for <c>?.</c>-chains is a forward improvement
/// (spec § 4.4 covers both, but the implementation root differs).
/// </para>
/// </remarks>
internal static class InvocationVisitor
{
    // Per spec § 4.4 chained dots are outdented by 1 column from the standard
    // 4-space indent (= 3 spaces past the receiver). At indent level X the
    // receiver line sits at column X*4 and each chain segment's dot sits at
    // column X*4+3 — visually hanging one space short of a full +1 indent.
    private const int ChainDotIndent = 3;

    private static readonly string ChainDotIndentText = new(' ', ChainDotIndent);

    public static Doc Build(InvocationExpressionSyntax invocation)
    {
        if (TryFlattenChain(invocation) is { } chainLayout)
        {
            return BuildChain(chainLayout);
        }
        return BuildSimple(invocation);
    }

    private static DocConcat BuildChain(ChainLayout chainLayout)
    {
        // Receiver on its own line; every subsequent segment hard-breaks and
        // emits ChainDotIndent literal spaces before the dot — see
        // BuildChainSegment for the outdented-dot positioning. Each segment
        // is `<dot><name><arglist>`; the inner argument list still chops if
        // ≥ 1 argument, with its own +1 indent stacked on top.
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
        // no argument list (a bare `.Name` part of a split qualified type name —
        // Plan 4 Task 24f gap 4) renders just the dotted name. The argument list is
        // built with ChainDotIndentText as a per-line prefix so a wrapped argument
        // lands a full +1 indent past this segment's `.Method(` — Plan 4 Task 24i.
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

    private static DocConcat BuildSimple(InvocationExpressionSyntax invocation)
        => new DocConcat(
            [
                ExpressionVisitor.Build(invocation.Expression),
                ArgumentListVisitor.Build(invocation.ArgumentList),
            ]);

    private static bool TryExtractSegment(
        InvocationExpressionSyntax invocation,
        out ChainSegment segment,
        out ExpressionSyntax inner)
    {
        // `receiver.Name(args)` — the chain segment is `.Name(args)`. We do
        // NOT match `?.` here: when an invocation participates in a `?.`-chain,
        // the OUTER syntax node is a ConditionalAccessExpressionSyntax, so this
        // detector (which dispatches from InvocationVisitor.Build) never sees
        // the chain root for those cases. See the class remarks.
        if (invocation.Expression is MemberAccessExpressionSyntax memberAccess)
        {
            segment = new ChainSegment(
                ArgumentList: invocation.ArgumentList,
                LeadingComment: CommentVisitor.BuildLeading(memberAccess.OperatorToken),
                NameText: memberAccess.Name.WithoutTrivia().NormalizeWhitespace().ToFullString().Trim(),
                OperatorText: memberAccess.OperatorToken.Text);
            inner = memberAccess.Expression;
            return true;
        }
        segment = default!;
        inner = null!;
        return false;
    }

    /// <summary>
    /// Walks the left-spine of <paramref name="invocation"/>, collecting chain
    /// segments. Returns null when the invocation isn't part of a chain (fewer than
    /// 2 links); otherwise returns the receiver + ordered segment list. A chain
    /// segment is a <c>.Name(...)</c> tail; the receiver is everything to the LEFT
    /// of the leftmost dot in the chain.
    /// <para>
    /// Plan 4 Task 24f gap 4: when the chain's innermost receiver is an object
    /// creation with a qualified type name (<c>new Text.StringBuilder()</c>), each
    /// dot inside that qualified name counts as a chain link too — the chain becomes
    /// <c>new Text</c> / <c>.StringBuilder()</c> / <c>.ToString()</c>.
    /// </para>
    /// </summary>
    private static ChainLayout? TryFlattenChain(InvocationExpressionSyntax invocation)
    {
        var segments = new List<ChainSegment>();
        ExpressionSyntax current = invocation;
        while (current is InvocationExpressionSyntax innerInvocation
            && TryExtractSegment(innerInvocation, out var segment, out var inner))
        {
            segments.Add(segment);
            current = inner;
        }

        // The innermost receiver may itself be `new Qualified.Type(args)`, whose
        // qualified-name dots count as chain links too (Plan 4 Task 24f gap 4).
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
