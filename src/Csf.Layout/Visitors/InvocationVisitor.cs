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

    /// <summary>
    /// True when <paramref name="invocation"/> is a member-access/call chain of 2 or
    /// more linked calls — the shape that <see cref="Build"/> renders broken (one
    /// <c>.Method()</c> segment per line). Plan 4 Task 24b rule 3 uses this to decide
    /// whether a lambda body must wrap.
    /// </summary>
    public static bool IsBreakingChain(InvocationExpressionSyntax invocation)
        => TryFlattenChain(invocation) is not null;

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
        // ChainDotIndent spaces stack on top of that as literal text.
        => new DocConcat(
            [
                new DocLine(LineMode.Hard),
                new DocText($"{ChainDotIndentText}{chainSegment.OperatorText}{chainSegment.NameText}"),
                ArgumentListVisitor.Build(chainSegment.ArgumentList),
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
    /// segments. Returns null when the invocation isn't part of a chain (only
    /// one call); otherwise returns the receiver + ordered segment list.
    /// A chain segment is a <c>.Name(...)</c> tail; the receiver is everything
    /// to the LEFT of the leftmost dot in the chain.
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

        if (segments.Count < 2)
        {
            return null;
        }
        segments.Reverse();
        return new ChainLayout(ExpressionVisitor.Build(current), segments);
    }

    private readonly record struct ChainLayout(Doc Receiver, IReadOnlyList<ChainSegment> Segments);

    private readonly record struct ChainSegment(
        ArgumentListSyntax ArgumentList,
        string NameText,
        string OperatorText);
}
