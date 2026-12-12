using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// The shared method-/member-access chain-chop layout (spec § 4.4). A "chain" is a
/// contiguous run of <c>.</c> member-access operators — each link is either a bare
/// property/field access (<c>.Name</c>) or an invocation (<c>.Method(args)</c>).
/// <para>
/// A chain of <b>2 or more links</b> chops <em>every</em> link, regardless of receiver
/// kind — so <c>Guid.NewGuid().ToString()</c> chops both the static leading link and
/// the trailing instance link.
/// </para>
/// <para>
/// For a chain with <b>exactly one link</b> the chop decision is made by classifying
/// the link's receiver:
/// <list type="bullet">
/// <item>a link whose receiver is a VALUE / instance (a local, parameter, field,
///   property, call result, <c>this</c>, <c>new X()</c>, a literal …) <b>chops</b> onto
///   its own continuation line, the dot at a flat <see cref="ChainDotIndent"/>-space
///   indent past the receiver;</item>
/// <item>a link whose receiver is a TYPE reference (a lone static member access —
///   <c>Guid.NewGuid()</c>, <c>Task.CompletedTask</c>, <c>string.Empty</c> …) stays
///   <b>inline</b>, attached to the type name.</item>
/// </list>
/// </para>
/// </summary>
/// <remarks>
/// The chain root is whichever syntax node sits at the top of the spine — an
/// <see cref="InvocationExpressionSyntax"/> when the chain ends in a call, a
/// <see cref="MemberAccessExpressionSyntax"/> when it ends in a bare property access
/// (<c>order.Customer.Name</c>). Both <see cref="InvocationVisitor"/> and
/// <see cref="MemberAccessVisitor"/> route through <see cref="TryBuild"/>, so a pure
/// property chain and a fluent-call chain chop to the identical shape.
///
/// <para>
/// Receiver classification is delegated to <see cref="ReceiverClassifier"/>, which
/// prefers the ambient <see cref="SemanticContext.Current"/> model and falls back to an
/// identifier-casing heuristic.
/// </para>
///
/// <para>
/// Only <see cref="MemberAccessExpressionSyntax"/> (dotted <em>expressions</em>) and
/// the invocations wrapping them count as chain links. A
/// <see cref="QualifiedNameSyntax"/> in type position (<c>System.Collections.List</c>
/// used as a type) is a <see cref="NameSyntax"/>, not an expression, so it never
/// reaches an expression visitor and never chops. The one place a qualified <em>name</em>
/// folds into a chain — a <c>new Qualified.Type()</c> chain receiver — is handled by
/// <see cref="SplitQualifiedObjectCreation"/>: each dot of the type name becomes a chain
/// segment and chops with the rest of the wrapped chain.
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
    // indent level X the receiver line sits at column X*4 and each chopping chain
    // segment's dot sits at column X*4+4. DocShape.LastLineIndent reads that many
    // literal spaces at the start of a line as one level.
    internal const int ChainDotIndent
        = 4;

    private static readonly string ChainDotIndentText
        = new(
            ' ',
            ChainDotIndent);

    /// <summary>
    /// Builds the chopped chain layout for <paramref name="expression"/> when it is the
    /// root of a chain in which at least one <c>.</c> link chops (its receiver is a
    /// value); returns null otherwise so the caller renders the fully inline form.
    /// <paramref name="expression"/> is the chain root, which is either an
    /// <see cref="InvocationExpressionSyntax"/> or a
    /// <see cref="MemberAccessExpressionSyntax"/>.
    /// </summary>
    /// <summary>
    /// The number of <c>.</c>-links in the chain rooted at <paramref name="expression"/> —
    /// 0 when it is not a member-access / invocation chain. A lone <c>x.Foo</c> or
    /// <c>x.Foo()</c> is one link; <c>x.Foo().Bar()</c> is two. Counts links regardless of
    /// whether they chop, so callers can apply their own depth threshold.
    /// </summary>
    public static int LinkCount(
        ExpressionSyntax expression)
    {
        var linkCount
            = 0;

        var expressionSyntax
            = expression;

        while (TryExtractSegment(expressionSyntax, out var inner, out _))
        {
            linkCount++;

            expressionSyntax
                = inner;
        }

        return linkCount;
    }

    public static Doc? TryBuild(
        ExpressionSyntax expression)
    {
        // Inside an interpolation hole that must stay on one line (a hole below C# 11),
        // the chain may not chop — its hard-broken form would emit CS8967. Return null so
        // the caller renders the fully inline chain; InterpolatedStringVisitor flattens it.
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

    private static DocConcat BuildChain(
        ChainLayout chainLayout)
    {
        // Receiver on the opening line. A chopping segment hard-breaks and emits
        // ChainDotIndent literal spaces before its dot; an inline (static-type) segment
        // is appended directly to the current line, attached to the type name.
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
        // The renderer reapplies the surrounding indent on the hard line; the
        // ChainDotIndent spaces stack on top of that as literal text. A segment with
        // no argument list (a bare `.Name`) renders just the dotted name. The argument
        // list is built with ChainDotIndentText as a per-line prefix so a wrapped
        // argument lands a full +1 indent past this segment's `.Method(`.
        // A `//` comment stranded before this segment's dot (`.Foo() // note\n.Bar()`)
        // is parked in the dot token's leading trivia — emit it on its own line(s)
        // above the segment so it survives the round-trip. A same-line trailing
        // comment after an inner segment (`.Select(...) // note` with `.ToList()` on
        // the next line) is parked on its terminal token's trailing trivia — emit it
        // glued to the segment's line. The last segment's belongs to the caller.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                chainSegment
                    .LeadingComment,
                new DocText(
                    $"{ChainDotIndentText}{chainSegment
                        .OperatorText}{chainSegment
                        .NameText}"),
                chainSegment
                    .TypeArguments is { } typeArguments
                    ? TypeArgumentListDoc
                        .Build(
                            ChainDotIndentText,
                            typeArguments)
                    : DocEmpty.Instance,
                chainSegment
                    .ArgumentList is null
                    ? DocEmpty.Instance
                    : ArgumentListVisitor
                        .Build(
                            chainSegment.ArgumentList,
                            ChainDotIndentText),
                chainSegment
                    .TrailingComment,
            ]);

    private static DocConcat BuildInlineSegment(
        ChainSegment chainSegment)
        // A static-type link stays attached to the current line: `.Name` / `.Method(...)`
        // with no leading break. Its argument list still chops (spec § 4.3) with the
        // ordinary indent — no chain-dot prefix, because the segment did not break.
        => new DocConcat(
            [
                chainSegment
                    .LeadingComment,
                new DocText(
                    $"{chainSegment
                        .OperatorText}{chainSegment
                        .NameText}"),
                chainSegment
                    .TypeArguments is { } typeArguments
                    ? TypeArgumentListDoc
                        .Build(
                            linePrefix: "",
                            typeArguments: typeArguments)
                    : DocEmpty.Instance,
                chainSegment
                    .ArgumentList is null
                    ? DocEmpty.Instance
                    : ArgumentListVisitor
                        .Build(
                            chainSegment.ArgumentList),
                chainSegment
                    .TrailingComment,
            ]);

    /// <summary>
    /// Walks the left-spine of <paramref name="root"/>, collecting chain segments. The
    /// spine alternates / interleaves <see cref="InvocationExpressionSyntax"/> (a
    /// <c>.Method(args)</c> link) and bare <see cref="MemberAccessExpressionSyntax"/>
    /// (a <c>.Name</c> property/field link). Each segment records whether it chops —
    /// decided by <see cref="ReceiverClassifier"/> from the link's receiver. Returns
    /// null when no segment chops (every link is a static-type access, or there are no
    /// links); otherwise returns the receiver + ordered segment list.
    /// <para>
    /// When the chain's innermost receiver is an object creation with a qualified type
    /// name (<c>new Text.StringBuilder()</c>), each dot inside that qualified name also
    /// becomes a chain segment, so a wrapped chain outdents the type-name dots too.
    /// </para>
    /// </summary>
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

        // The innermost receiver may itself be `new Qualified.Type(args)`, whose
        // qualified-name dots count as (always-inline) chain links too.
        var receiver
            = SplitQualifiedObjectCreation(
                expressionSyntax,
                segments)
                ?? new Lazy<Doc>(
                    () => ExpressionVisitor.Build(expressionSyntax));

        if (segments.Count == 0)
        {
            return null;
        }

        // The chain's own last token (the outermost link's `)` or name, collected first)
        // is the caller's to comment on: a binary operand, argument, switch arm or
        // initializer element splices that token's trailing comment after its own
        // separator, as it does for every other expression. Emitting it here as well
        // printed it twice (`F(x) // note // note`) or put the caller's comma after it.
        segments[0]
            = segments[0] with
            {
                TrailingComment = DocEmpty.Instance,
            };

        // A chain of 2+ links chops every link — the per-link static/instance test
        // (and the 1-link static-stays-inline exception) applies ONLY to a chain with
        // exactly one link. So `Guid.NewGuid().ToString()` (2 links) chops the static
        // leading link too. A 1-link chain keeps the per-link decision: a lone static
        // access stays inline, a lone instance access chops.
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
            receiver.Value,
            segments);
    }

    /// <summary>
    /// Promotes every link in a multi-link chain to chop. A chain with 2 or more links
    /// chops all of them regardless of receiver kind; the static-stays-inline exception
    /// survives only for a chain with exactly one link, whose
    /// <see cref="ChainSegment.Chops"/> flag is left as <see cref="ReceiverClassifier"/>
    /// decided. Type-name dots split out of a <c>new Qualified.Type()</c> receiver count
    /// as links and chop with the rest — a wrapped <c>new Text.StringBuilder().ToString()</c>
    /// outdents <c>.StringBuilder()</c> onto its own line.
    /// </summary>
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
            if (segment.Chops)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Peels one chain link off the top of <paramref name="expression"/>: a
    /// <c>.Method(args)</c> invocation link or a bare <c>.Name</c> member-access link.
    /// <paramref name="inner"/> is the link's receiver — the expression to the left of
    /// the dot — which both continues the spine walk and decides whether the link chops.
    /// We do NOT match <c>?.</c> here — a <c>?.</c>-chain's outer node is a
    /// <see cref="ConditionalAccessExpressionSyntax"/>, so this detector never sees it.
    /// </summary>
    private static bool TryExtractSegment(
        ExpressionSyntax expression,
        out ExpressionSyntax inner,
        out ChainSegment segment)
    {
        // `receiver.Name(args)` — an invocation link; segment is `.Name(args)`.
        if (expression is InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax invokedMember
            } invocation)
        {
            inner
                = invokedMember
                    .Expression;

            segment
                = SegmentFrom(
                    invocation.ArgumentList,
                    invokedMember,
                    inner);

            return true;
        }

        // `receiver.Name` — a bare property/field link; segment is `.Name`.
        if (expression is MemberAccessExpressionSyntax memberAccess)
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

    private static ChainSegment SegmentFrom(
        ArgumentListSyntax? argumentList,
        MemberAccessExpressionSyntax memberAccess,
        ExpressionSyntax receiver)
        => new(
            ArgumentList: argumentList,
            // #305 ruling 2026-08-28: an ARGUMENT-BEARING static method
            // invocation link chops like a value link — `Factory` ⏎
            // `.Create(1, 2)` — the glued `Type.Method(` head "looks
            // weird". Zero-argument calls (`Console.WriteLine()`,
            // `Guid.NewGuid()`) and type-receiver ACCESSORS
            // (`Locale.EnGb`) are value atoms and ride inline; 1-link
            // static calls in ARGUMENT position stay inline via
            // ArgumentListVisitor's atom rule.
            Chops: ReceiverClassifier
                .ReceiverChops(
                    receiver)
                || argumentList is
                {
                    Arguments.Count: > 0
                },
            LeadingComment: CommentVisitor
                .BuildLeading(
                    memberAccess.OperatorToken),
            NameText: ChoppableTypeArguments(
                memberAccess.Name) is null
                ? SimpleNameRendering
                    .TextWithoutTrivia(
                        memberAccess.Name)
                : ((GenericNameSyntax)memberAccess
                    .Name)
                    .Identifier
                    .Text,
            OperatorText: memberAccess
                .OperatorToken
                .Text,
            // A same-line comment after this segment (`.Select(...) // note`) is
            // parked on its terminal token's trailing trivia — the `)` of an
            // invocation segment, or the name token of a bare `.Name` segment.
            TrailingComment: CommentVisitor
                .BuildTrailing(
                    argumentList is null
                        ? memberAccess
                            .Name
                            .GetLastToken()
                        : argumentList
                            .CloseParenToken),
            TypeArguments: ChoppableTypeArguments(
                memberAccess.Name));

    /// <summary>
    /// When <paramref name="current"/> is <c>new Qualified.Type(args)</c>, splits the
    /// qualified type name's dots into extra chain segments (appended to
    /// <paramref name="segments"/>) and returns a lazy bare <c>new &lt;leftmost&gt;</c>
    /// receiver. Returns null when <paramref name="current"/> is not a qualified-type
    /// object creation, so the caller builds the receiver itself — and never recurses
    /// back through <see cref="ExpressionVisitor"/> until after the chain-length check.
    /// <para>
    /// Each split segment is created with <see cref="ChainSegment.Chops"/> <c>= false</c>;
    /// the chain-length gate then promotes it along with the outer <c>.Member</c> links
    /// (a <c>new Qualified.Type()</c> chain always has 2+ segments, so the gate always
    /// fires) — every dot of the wrapped chain, type-name dots included, outdents.
    /// </para>
    /// </summary>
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

        // The rightmost name component carries the object-creation's argument list;
        // each intermediate component is a bare `.Name` segment; the leftmost stays
        // with the `new` keyword as the receiver. The chain-length gate sets Chops.
        segments
            .Add(
                new ChainSegment(
                    ArgumentList: creation.ArgumentList,
                    Chops: false,
                    LeadingComment: CommentVisitor
                        .BuildLeading(
                            qualifiedName.DotToken),
                    NameText: SimpleNameRendering
                        .TextWithoutTrivia(
                            qualifiedName.Right),
                    OperatorText: qualifiedName
                        .DotToken
                        .Text,
                    TrailingComment: DocEmpty.Instance));

        var nameSyntax
            = qualifiedName
                .Left;

        while (nameSyntax is QualifiedNameSyntax innerQualified)
        {
            segments
                .Add(
                    new ChainSegment(
                        ArgumentList: null,
                        Chops: false,
                        LeadingComment: CommentVisitor
                            .BuildLeading(
                                innerQualified.DotToken),
                        NameText: SimpleNameRendering
                            .TextWithoutTrivia(
                                innerQualified.Right),
                        OperatorText: innerQualified
                            .DotToken
                            .Text,
                        TrailingComment: DocEmpty.Instance));

            nameSyntax
                = innerQualified
                    .Left;
        }

        var receiverText
            = $"new {nameSyntax
                .WithoutTrivia()
                .NormalizeSpacing()
                .ToFullString()
                .Trim()}";

        return new Lazy<Doc>(() => new DocText(receiverText));
    }

    private readonly record struct ChainLayout(
        Doc Receiver,
        IReadOnlyList<ChainSegment> Segments);

    /// <summary>
    /// The type argument list of a generic method link that can chop, or null.
    /// </summary>
    private static TypeArgumentListSyntax? ChoppableTypeArguments(
        SimpleNameSyntax name)
        => name is GenericNameSyntax generic
            && TypeArgumentListDoc
                .HoldsAChop(
                    generic.TypeArgumentList)
            ? generic
                .TypeArgumentList
            : null;

    /// <summary>
    /// One link. <see cref="TypeArguments"/> is set only for a generic method whose type
    /// argument list can chop (<see cref="TypeArgumentListDoc.CanChop"/>); then
    /// <see cref="NameText"/> is the bare name and the list is built after it.
    /// </summary>
    private readonly record struct ChainSegment(
        ArgumentListSyntax? ArgumentList,
        bool Chops,
        Doc LeadingComment,
        string NameText,
        string OperatorText,
        Doc TrailingComment,
        TypeArgumentListSyntax? TypeArguments = null);
}
