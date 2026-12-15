using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a conditional-access expression: <c>receiver?.WhenNotNull</c>.
/// Spec § 4.4 — <c>?.</c>-chains take the identical chop treatment as <c>.</c>-chains:
/// one link per line, the operator at line start, four spaces past the receiver line.
/// </summary>
/// <remarks>
/// A <c>?.</c>-chain shapes differently from a dotted chain: the outer node is a
/// <see cref="ConditionalAccessExpressionSyntax"/> whose <c>WhenNotNull</c> holds the
/// rest of the chain anchored on a <see cref="MemberBindingExpressionSyntax"/>
/// (<c>.Name</c>) or <see cref="ElementBindingExpressionSyntax"/> (<c>[i]</c>), with
/// invocations / element accesses / <c>!</c> suppressions / further bindings layered
/// on top — so <see cref="ChainChop"/>'s member-access spine walk never sees it and it
/// shipped flat (spec § 4.4 promised the chop from day one; the Task 15 placeholder
/// rendered <c>WhenNotNull</c> as one normalized string, #303 ruling 2, 2026-08-27).
/// <para>
/// The chop decision mirrors <see cref="ReceiverClassifier"/>: the first link chops iff
/// the receiver is a value — which a <c>?.</c> receiver almost always is (a type cannot
/// be null-tested); every later link's receiver is the previous link's value. A shape
/// this decomposition doesn't recognize falls back to the previous inline rendering, so
/// unknown syntax degrades to the old behavior rather than mis-rendering.
/// </para>
/// </remarks>
internal static class ConditionalAccessVisitor
{
    // Same convention as ChainChop.ChainDotIndentText: chopped links sit a flat
    // one level (+4) past the receiver line as a literal prefix, so a wrapped
    // chain never re-indents with context.
    private const string LinkIndentText
        = "    ";

    public static Doc Build(
        ConditionalAccessExpressionSyntax conditionalAccess)
    {
        var links
            = TryFlattenLinks(
                conditionalAccess,
                out var tailAssignment);

        // In an interpolation hole the chain stays on one line (InterpolatedStringVisitor),
        // as ChainChop's does: its links carry their indent as text, which flattening the
        // hole would leave behind (`{result.Error     ?.Trim()}`).
        if (links is null
            || SemanticContext.InFlatInterpolationHole
            || !ReceiverClassifier
                .ReceiverChops(
                    conditionalAccess.Expression)
            || CommentVisitor
                .SameLineTrailingComments(
                    conditionalAccess.OperatorToken) is not DocEmpty)
        {
            return BuildInline(
                conditionalAccess);
        }

        List<Doc> docList
            = new(
                links.Count * 2 + 2)
            {
                ExpressionVisitor
                    .Build(
                        conditionalAccess.Expression),
            };

        foreach (var link in links)
        {
            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            docList
                .Add(
                    new DocText(
                        $"{LinkIndentText}{link}"));
        }

        if (tailAssignment is not null)
        {
            // `receiver?.chain = rhs` parses as a ConditionalAccessExpression
            // CONTAINING the assignment, so it never reaches
            // AssignmentVisitor.BuildStatement — emit the identical `=`
            // continuation shape here (operator at line start, one level in,
            // same column as the chopped links).
            docList
                .Add(
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                new DocLine(
                                    LineMode.Hard),
                                new DocText(
                                    $"{tailAssignment
                                        .OperatorToken
                                        .Text} "),
                                ExpressionVisitor
                                    .BuildBodyLevelInline(
                                        tailAssignment.Right),
                            ])));
        }

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// The previous inline form: receiver, <c>?.</c>, and the whole
    /// <c>WhenNotNull</c> branch as one normalized string.
    /// </summary>
    private static DocConcat BuildInline(
        ConditionalAccessExpressionSyntax conditionalAccess)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        conditionalAccess.Expression),
                CommentVisitor
                    .TokenThen(
                        conditionalAccess
                            .OperatorToken
                            .Text,
                        conditionalAccess.OperatorToken,
                        TailInline(
                            conditionalAccess.WhenNotNull)),
            ]);

    /// <summary>
    /// The tail after <c>?</c> as text, as it has always been, unless a comment sits inside it:
    /// then token by token, so a comment after a dot (<c>?./* why */ Name</c>) stays where it was
    /// written instead of being dropped by the text (#384). An argument list or an index inside
    /// the tail stays text either way, as the whole tail is without comments.
    /// </summary>
    private static Doc TailInline(
        ExpressionSyntax tail)
        => CommentVisitor
            .HasNothingButWhitespaceInside(
                tail)
            ? new DocText(
                NormalizedText
                    .SafeNormalizedText(
                        tail)
                    .Trim())
            : TailWithComments(
                tail);

    private static Doc TailWithComments(
        ExpressionSyntax tail)
        => tail switch
        {
            MemberBindingExpressionSyntax memberBinding => DotThenName(
                memberBinding.OperatorToken,
                memberBinding.Name),
            MemberAccessExpressionSyntax memberAccess =>
                new DocConcat(
                    [
                        TailWithComments(
                            memberAccess.Expression),
                        DotThenName(
                            memberAccess.OperatorToken,
                            memberAccess.Name),
                    ]),
            InvocationExpressionSyntax invocation =>
                new DocConcat(
                    [
                        TailWithComments(
                            invocation.Expression),
                        new DocText(
                            NormalizedText
                                .SafeNormalizedText(
                                    invocation.ArgumentList)
                                .Trim()),
                    ]),
            ConditionalAccessExpressionSyntax nested =>
                new DocConcat(
                    [
                        TailWithComments(
                            nested.Expression),
                        CommentVisitor
                            .TokenThen(
                                nested
                                    .OperatorToken
                                    .Text,
                                nested.OperatorToken,
                                TailWithComments(
                                    nested.WhenNotNull)),
                    ]),
            _ => new DocText(
                NormalizedText
                    .SafeNormalizedText(
                        tail)
                    .Trim()),
        };

    private static DocConcat DotThenName(
        SyntaxToken dot,
        SimpleNameSyntax name)
        => new DocConcat(
            [
                CommentVisitor.BuildLeading(dot) is DocEmpty
                    ? DocEmpty.Instance
                    : new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            CommentVisitor
                                .BuildLeading(
                                    dot),
                        ]),
                CommentVisitor
                    .TokenThen(
                        dot.Text,
                        dot,
                        new DocText(
                            SimpleNameRendering
                                .TextWithoutTrivia(
                                    name))),
            ]);

    /// <summary>
    /// True when <paramref name="conditionalAccess"/> renders on multiple lines — the
    /// wrapping-predicate mirror of <see cref="Build"/>, for
    /// <see cref="ExpressionWrapping.Wraps"/>.
    /// </summary>
    public static bool WouldChop(
        ConditionalAccessExpressionSyntax conditionalAccess)
        => TryFlattenLinks(
            conditionalAccess,
            out _) is not null
            && ReceiverClassifier
                .ReceiverChops(
                    conditionalAccess.Expression);

    /// <summary>
    /// Flattens the chain hanging off <paramref name="conditionalAccess"/> into one
    /// rendered link text per line: <c>a?.b!.c[i](x)</c> becomes
    /// <c>["?.b!", ".c[i](x)"]</c>. Returns null when the shape holds a node kind the
    /// decomposition doesn't recognize — the caller then keeps the inline rendering.
    /// </summary>
    private static List<string>? TryFlattenLinks(
        ConditionalAccessExpressionSyntax conditionalAccess,
        out AssignmentExpressionSyntax? tailAssignment)
    {
        List<string> links
            = new();

        FlattenState state
            = new();

        var flattened
            = AppendLinks(
                conditionalAccess.WhenNotNull,
                links,
                "?.",
                state);

        tailAssignment
            = state
                .TailAssignment;

        return flattened
            ? links
            : null;
    }

    /// <summary>
    /// Decomposes <paramref name="expression"/> — a <c>WhenNotNull</c> branch or a
    /// left-spine slice of one — appending one entry per chain link to
    /// <paramref name="links"/> in source order. <paramref name="operatorText"/> is the
    /// operator that introduced this branch (<c>?.</c> for the branch anchor; <c>.</c>
    /// for ordinary continuations). Postfixes (<c>(args)</c>, <c>[args]</c>, <c>!</c>)
    /// attach to the link they follow.
    /// </summary>
    private static bool AppendLinks(
        ExpressionSyntax expression,
        List<string> links,
        string operatorText,
        FlattenState state)
    {
        switch (expression)
        {
            // `chain = rhs` — a null-conditional assignment statement nests the
            // assignment inside the conditional access; the chain is its Left
            // and the `= rhs` tail renders as an `=` continuation line.
            case AssignmentExpressionSyntax assignment:
            {
                state
                    .TailAssignment
                    = assignment;

                return AppendLinks(
                    assignment.Left,
                    links,
                    operatorText,
                    state);
            }
            // `.Name` — the anchor binding the introducing operator pairs with.
            case MemberBindingExpressionSyntax memberBinding:
            {
                // A `//` comment after the dot ends its line, which a text link cannot do:
                // the chain is laid out inline, token by token (TailWithComments).
                if (CommentVisitor
                    .HasSameLineTrailingLineComment(
                        memberBinding.OperatorToken))
                {
                    return false;
                }

                links
                    .Add(
                        $"{operatorText}{CommentVisitor
                            .InlineBlockCommentsAfter(
                                memberBinding.OperatorToken)}{SimpleNameRendering
                            .TextWithoutTrivia(
                                memberBinding.Name)}");

                return true;
            }
            // `[args]` — an element binding (`a?[i]`); the introducing `?`
            // renders with the brackets.
            case ElementBindingExpressionSyntax elementBinding:
            {
                links
                    .Add(
                        $"{operatorText
                            .TrimEnd(
                                '.')}{NormalizedText
                            .SafeNormalizedText(
                                elementBinding.ArgumentList)
                            .Trim()}");

                return true;
            }
            // `inner.Name` — an ordinary continuation link past the binding.
            case MemberAccessExpressionSyntax memberAccess:
            {
                return !CommentVisitor
                    .HasSameLineTrailingLineComment(
                        memberAccess.OperatorToken)
                    && AppendLinks(
                        memberAccess.Expression,
                        links,
                        operatorText,
                        state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: true,
                        text: $".{CommentVisitor
                            .InlineBlockCommentsAfter(
                                memberAccess.OperatorToken)}{SimpleNameRendering
                            .TextWithoutTrivia(
                                memberAccess.Name)}");
            }
            // `inner(args)` — an invocation postfix on the current link.
            case InvocationExpressionSyntax invocation:
            {
                return AppendLinks(
                    invocation.Expression,
                    links,
                    operatorText,
                    state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        text: NormalizedText
                            .SafeNormalizedText(
                                invocation.ArgumentList)
                            .Trim());
            }
            // `inner[args]` — an element-access postfix on the current link.
            case ElementAccessExpressionSyntax elementAccess:
            {
                return AppendLinks(
                    elementAccess.Expression,
                    links,
                    operatorText,
                    state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        text: NormalizedText
                            .SafeNormalizedText(
                                elementAccess.ArgumentList)
                            .Trim());
            }
            // `inner!` — a null-suppression postfix on the current link.
            case PostfixUnaryExpressionSyntax postfixUnary when postfixUnary
                .IsKind(
                    SyntaxKind.SuppressNullableWarningExpression):
            {
                return AppendLinks(
                    postfixUnary.Operand,
                    links,
                    operatorText,
                    state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        text: "!");
            }
            // `inner?.rest` — a nested conditional access continues the chain.
            case ConditionalAccessExpressionSyntax nested:
            {
                return AppendLinks(
                    nested.Expression,
                    links,
                    operatorText,
                    state)
                    && AppendLinks(
                        nested.WhenNotNull,
                        links,
                        "?.",
                        state);
            }
            default:
            {
                return false;
            }
        }
    }

    private static bool AppendPostfixOrLink(
        List<string> links,
        bool newLink,
        string text)
    {
        if (links.Count == 0)
        {
            return false;
        }

        if (newLink)
        {
            links
                .Add(
                    text);
        }
        else
        {
            links[^1]
                += text;
        }

        return true;
    }

    /// <summary>
    /// Carries the one piece of the chain that isn't a link: the trailing
    /// assignment of a <c>receiver?.chain = rhs</c> statement, which Roslyn
    /// nests INSIDE the conditional access.
    /// </summary>
    private sealed class FlattenState
    {
        public AssignmentExpressionSyntax? TailAssignment { get; set; }
    }
}
