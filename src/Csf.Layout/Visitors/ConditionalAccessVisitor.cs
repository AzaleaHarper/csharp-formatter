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
    // Same convention as ChainChop.ChainDotIndentText: chopped links sit a flat one
    // level past the receiver line as a literal prefix in the file's indent unit, so a
    // wrapped chain never re-indents with context.
    private static string LinkIndentText
        => SemanticContext.IndentUnit;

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
                        LinkIndentText));

            docList
                .AddRange(
                    link);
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
                            conditionalAccess.WhenNotNull,
                            conditionalAccess.GetLastToken())),
            ]);

    /// <summary>
    /// The tail after <c>?</c> as text, as it has always been, unless a comment sits inside it:
    /// then token by token, so a comment after a dot (<c>?./* why */ Name</c>) stays where it was
    /// written instead of being dropped by the text (#384). An argument list or an index inside
    /// the tail stays text either way, as the whole tail is without comments.
    /// </summary>
    private static Doc TailInline(
        ExpressionSyntax tail,
        SyntaxToken lastToken)
        => CommentVisitor
            .HasNothingButWhitespaceInside(
                tail)
            ? new DocText(
                NormalizedText
                    .SafeNormalizedText(
                        tail)
                    .Trim())
            : TailWithComments(
                tail,
                lastToken);

    private static Doc TailWithComments(
        ExpressionSyntax tail,
        SyntaxToken lastToken)
        => tail switch
        {
            MemberBindingExpressionSyntax memberBinding => DotThenName(
                memberBinding.OperatorToken,
                memberBinding.Name,
                lastToken),
            MemberAccessExpressionSyntax memberAccess =>
                new DocConcat(
                    [
                        TailWithComments(
                            memberAccess.Expression,
                            lastToken),
                        DotThenName(
                            memberAccess.OperatorToken,
                            memberAccess.Name,
                            lastToken),
                    ]),
            InvocationExpressionSyntax invocation =>
                new DocConcat(
                    [
                        TailWithComments(
                            invocation.Expression,
                            lastToken),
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
                            nested.Expression,
                            lastToken),
                        CommentVisitor
                            .TokenThen(
                                nested
                                    .OperatorToken
                                    .Text,
                                nested.OperatorToken,
                                TailWithComments(
                                    nested.WhenNotNull,
                                    lastToken)),
                    ]),
            _ => new DocText(
                NormalizedText
                    .SafeNormalizedText(
                        tail)
                    .Trim()),
        };

    private static DocConcat DotThenName(
        SyntaxToken dot,
        SimpleNameSyntax name,
        SyntaxToken lastToken)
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
                // A comment after the name, before the next link; the expression's last
                // token's belongs to the caller.
                name.GetLastToken() == lastToken
                    ? DocEmpty.Instance
                    : CommentVisitor
                        .TrailingCommentsBeforeCloser(
                            name.GetLastToken()),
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
    // Each link is the Docs of one chopped line past its indent prefix: its text, and an
    // invocation's argument list as ArgumentListVisitor builds it, so the arguments chop
    // as a `.` chain's do (audit L1, 2026-12-13: a `?.` call kept an 88-column line).
    private static List<List<Doc>>? TryFlattenLinks(
        ConditionalAccessExpressionSyntax conditionalAccess,
        out AssignmentExpressionSyntax? tailAssignment)
    {
        List<List<Doc>> links
            = new();

        FlattenState state
            = new()
            {
                LastToken = conditionalAccess.GetLastToken(),
            };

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
        List<List<Doc>> links,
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
                        [
                            new DocText(
                                $"{operatorText}{CommentVisitor
                                    .InlineBlockCommentsAfter(
                                        memberBinding.OperatorToken)}{SimpleNameRendering
                                    .TextWithoutTrivia(
                                        memberBinding.Name)}"),
                            CommentAfter(
                                memberBinding
                                    .Name
                                    .GetLastToken(),
                                state),
                        ]);

                return true;
            }
            // `[args]` — an element binding (`a?[i]`); the introducing `?`
            // renders with the brackets.
            case ElementBindingExpressionSyntax elementBinding:
            {
                links
                    .Add(
                        [
                            new DocText(
                                $"{operatorText
                                    .TrimEnd(
                                        '.')}{NormalizedText
                                    .SafeNormalizedText(
                                        elementBinding.ArgumentList)
                                    .Trim()}"),
                        ]);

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
                        part: new DocText(
                            $".{CommentVisitor
                                .InlineBlockCommentsAfter(
                                    memberAccess.OperatorToken)}{SimpleNameRendering
                                .TextWithoutTrivia(
                                    memberAccess.Name)}"))
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        part: CommentAfter(
                            memberAccess
                                .Name
                                .GetLastToken(),
                            state));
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
                        part: ArgumentListVisitor
                            .Build(
                                invocation.ArgumentList,
                                LinkIndentText))
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        part: CommentAfter(
                            invocation
                                .ArgumentList
                                .CloseParenToken,
                            state));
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
                        part: new DocText(
                            NormalizedText
                                .SafeNormalizedText(
                                    elementAccess.ArgumentList)
                                .Trim()));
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
                        part: new DocText(
                            "!"));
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

    /// <summary>
    /// Carries the one piece of the chain that isn't a link: the trailing
    /// assignment of a <c>receiver?.chain = rhs</c> statement, which Roslyn
    /// nests INSIDE the conditional access.
    /// </summary>
    // The same-line comments after a link's last token (`?.Inner /* mid */ ?.Next`,
    // `?.Inner // note` with the next link below), on the link's line: the next link starts
    // a new line anyway. The chain's own last token is left to the caller, which owns the
    // comment after the whole expression (CommentVisitor.OwnedTrailingComment). Left out,
    // the round-trip check refused the file (audit RF3, 2026-12-13).
    private static Doc CommentAfter(
        SyntaxToken token,
        FlattenState state)
        => token == state.LastToken
            ? DocEmpty.Instance
            : CommentVisitor
                .SameLineTrailingComments(
                    token);

    private static bool AppendPostfixOrLink(
        List<List<Doc>> links,
        bool newLink,
        Doc part)
    {
        if (links.Count == 0)
        {
            return false;
        }

        if (newLink)
        {
            links
                .Add(
                    [
                        part,
                    ]);
        }
        else
        {
            links[^1]
                .Add(
                    part);
        }

        return true;
    }

    private sealed class FlattenState
    {
        public SyntaxToken LastToken { get; init; }

        public AssignmentExpressionSyntax? TailAssignment { get; set; }
    }
}
