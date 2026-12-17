using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a conditional-access chain, <c>receiver?.a.b()</c>, which breaks
/// one link per line as a <c>.</c> chain does (spec § 4); a single <c>?.</c> member or
/// element access with no argument list is an atom and stays on its receiver's line
/// (spec § 3).
/// </summary>
/// <remarks>
/// Roslyn shapes a <c>?.</c> chain as a <see cref="ConditionalAccessExpressionSyntax"/>
/// whose <c>WhenNotNull</c> holds the rest of the chain, anchored on a member or element
/// binding, so <see cref="ChainChop"/>'s spine walk never sees it. A shape the
/// decomposition does not recognise falls back to the inline rendering rather than
/// mis-rendering.
/// </remarks>
internal static class ConditionalAccessVisitor
{
    // The link indent is literal text in the file's indent unit, as ChainChop's dot indent
    // is, so a chopped chain never re-indents with context.
    private static string LinkIndentText
        => SemanticContext.IndentUnit;

    public static Doc Build(
        ConditionalAccessExpressionSyntax conditionalAccess)
    {
        var linksChop
            = !IsSingleAccess(
                conditionalAccess
                    .WhenNotNull);

        var links
            = TryFlattenLinks(
                conditionalAccess,
                linksChop,
                out var tailAssignment);

        // Flattening an interpolation hole would leave the links' literal indent behind
        // (`{result.Error     ?.Trim()}`), so the chain stays on one line there.
        if (links is null
            || SemanticContext.InFlatInterpolationHole
            || !ReceiverClassifier
                .ReceiverChops(
                    conditionalAccess
                        .Expression)
            || CommentVisitor
                .HasSameLineTrailingComment(
                    conditionalAccess
                        .OperatorToken))
        {
            return BuildInline(
                conditionalAccess);
        }

        List<Doc> docList
            = new(
                links.Count * 2
                    + 2)
            {
                ExpressionVisitor
                    .Build(
                        conditionalAccess
                            .Expression),
            };

        foreach (var link in links)
        {
            if (linksChop)
            {
                docList
                    .Add(
                        DocLine.Hard);

                docList
                    .Add(
                        new DocText(
                            LinkIndentText));
            }

            docList
                .AddRange(
                    link);
        }

        if (tailAssignment is not null)
        {
            // `receiver?.chain = rhs` parses as a conditional access containing the
            // assignment, so it never reaches AssignmentVisitor.BuildStatement; the `=`
            // continuation line is emitted here (spec § 4).
            docList
                .Add(
                    new DocIndent(
                        1,
                        new DocConcat(
                            [
                                DocLine.Hard,
                                new DocText(
                                    $"{tailAssignment
                                        .OperatorToken
                                        .Text} "),
                                ExpressionVisitor
                                    .Build(
                                        tailAssignment
                                            .Right),
                            ])));
        }

        return new DocConcat(
            docList);
    }

    // One `?.` member or element access, an index or `!` after it included, with no
    // argument list: an atom (spec § 3). An assignment's target is judged the same way,
    // since `o?.Id = v` keeps `o?.Id` whole as `o.Id = v` does.
    private static bool IsSingleAccess(
        ExpressionSyntax whenNotNull)
    {
        var expression
            = whenNotNull is AssignmentExpressionSyntax assignment
                ? assignment
                    .Left
                : whenNotNull;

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
                    return expression is MemberBindingExpressionSyntax
                        or ElementBindingExpressionSyntax;
                }
            }
        }
    }

    private static DocConcat BuildInline(
        ConditionalAccessExpressionSyntax conditionalAccess)
        => new DocConcat(
            [
                ExpressionVisitor
                    .Build(
                        conditionalAccess
                            .Expression),
                CommentVisitor
                    .TokenThen(
                        conditionalAccess
                            .OperatorToken
                            .Text,
                        conditionalAccess
                            .OperatorToken,
                        TailInline(
                            conditionalAccess
                                .WhenNotNull,
                            conditionalAccess
                                .GetLastToken())),
            ]);

    // A tail holding a comment cannot be text (the text would drop a comment after a dot),
    // so it is laid out token by token.
    private static Doc TailInline(
        ExpressionSyntax tail,
        SyntaxToken lastToken)
        => CommentVisitor
            .HasNothingButWhitespaceInside(
                tail)
            ? new DocText(
                NormalizedText
                    .SafeFlatText(
                        tail))
            : TailWithComments(
                tail,
                lastToken);

    private static Doc TailWithComments(
        ExpressionSyntax tail,
        SyntaxToken lastToken)
        => tail switch
        {
            MemberBindingExpressionSyntax memberBinding => DotThenName(
                memberBinding
                    .OperatorToken,
                memberBinding
                    .Name,
                lastToken),
            MemberAccessExpressionSyntax memberAccess => new DocConcat(
                [
                    TailWithComments(
                        memberAccess
                            .Expression,
                        lastToken),
                    DotThenName(
                        memberAccess
                            .OperatorToken,
                        memberAccess
                            .Name,
                        lastToken),
                ]),
            InvocationExpressionSyntax invocation => new DocConcat(
                [
                    TailWithComments(
                        invocation
                            .Expression,
                        lastToken),
                    new DocText(
                        NormalizedText
                            .SafeFlatText(
                                invocation
                                    .ArgumentList)),
                ]),
            ConditionalAccessExpressionSyntax nested => new DocConcat(
                [
                    TailWithComments(
                        nested
                            .Expression,
                        lastToken),
                    CommentVisitor
                        .TokenThen(
                            nested
                                .OperatorToken
                                .Text,
                            nested
                                .OperatorToken,
                            TailWithComments(
                                nested
                                    .WhenNotNull,
                                lastToken)),
                ]),
            _ => new DocText(
                NormalizedText
                    .SafeFlatText(
                        tail)),
        };

    private static DocConcat DotThenName(
        SyntaxToken dot,
        SimpleNameSyntax name,
        SyntaxToken lastToken)
        => new DocConcat(
            [
                CommentVisitor
                    .HasLeadingCommentOrDirective(
                        dot)
                    ? new DocConcat(
                        [
                            DocLine.Hard,
                            CommentVisitor
                                .BuildLeading(
                                    dot)
                        ])
                    : DocEmpty.Instance,
                CommentVisitor
                    .TokenThen(
                        dot
                            .Text,
                        dot,
                        new DocText(
                            SimpleNameRendering
                                .TextWithoutTrivia(
                                    name))),
                // The comment after the expression's last token belongs to the caller.
                name.GetLastToken() == lastToken
                    ? DocEmpty.Instance
                    : CommentVisitor
                        .TrailingCommentsBeforeCloser(
                            name
                                .GetLastToken()),
            ]);

    // One entry per link: `a?.b!.c[i](x)` gives `["?.b!", ".c[i](x)"]`, an invocation's
    // argument list built by ArgumentListVisitor so it chops as a `.` chain's does. Null
    // when the shape holds a node kind the decomposition does not recognise.
    private static List<List<Doc>>? TryFlattenLinks(
        ConditionalAccessExpressionSyntax conditionalAccess,
        bool linksChop,
        out AssignmentExpressionSyntax? tailAssignment)
    {
        List<List<Doc>> links
            = new();

        FlattenState state
            = new()
            {
                LastToken = conditionalAccess.GetLastToken(),
                LinksChop = linksChop,
            };

        var flattened
            = AppendLinks(
                conditionalAccess
                    .WhenNotNull,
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

    // `operatorText` is the operator that introduced this branch: `?.` for a branch
    // anchor, `.` for an ordinary continuation. Postfixes (`(args)`, `[args]`, `!`) attach
    // to the link they follow.
    private static bool AppendLinks(
        ExpressionSyntax expression,
        List<List<Doc>> links,
        string operatorText,
        FlattenState state)
    {
        switch (expression)
        {
            case AssignmentExpressionSyntax assignment:
            {
                state
                    .TailAssignment
                    = assignment;

                return AppendLinks(
                    assignment
                        .Left,
                    links,
                    operatorText,
                    state);
            }
            case MemberBindingExpressionSyntax memberBinding:
            {
                // A `//` comment after the dot ends its line, which a text link cannot do.
                if (CommentVisitor
                    .HasSameLineTrailingLineComment(
                        memberBinding
                            .OperatorToken))
                {
                    return false;
                }

                links
                    .Add(
                        [
                            new DocText(
                                $"{operatorText}{CommentVisitor
                                    .InlineBlockCommentsAfter(
                                        memberBinding
                                            .OperatorToken)}{SimpleNameRendering
                                    .TextWithoutTrivia(
                                        memberBinding
                                            .Name)}"),
                            CommentAfter(
                                memberBinding
                                    .Name
                                    .GetLastToken(),
                                state),
                        ]);

                return true;
            }
            case ElementBindingExpressionSyntax elementBinding:
            {
                links
                    .Add(
                        [
                            new DocText(
                                operatorText
                                    .TrimEnd(
                                        '.')),
                            Brackets(
                                elementBinding
                                    .ArgumentList,
                                state),
                        ]);

                return true;
            }
            case MemberAccessExpressionSyntax memberAccess:
            {
                return !CommentVisitor
                    .HasSameLineTrailingLineComment(
                        memberAccess
                            .OperatorToken)
                    && AppendLinks(
                        memberAccess
                            .Expression,
                        links,
                        operatorText,
                        state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: true,
                        part: new DocText(
                            $".{CommentVisitor
                                .InlineBlockCommentsAfter(
                                    memberAccess
                                        .OperatorToken)}{SimpleNameRendering
                                .TextWithoutTrivia(
                                    memberAccess
                                        .Name)}"))
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        part: CommentAfter(
                            memberAccess
                                .Name
                                .GetLastToken(),
                            state));
            }
            case InvocationExpressionSyntax invocation:
            {
                return AppendLinks(
                    invocation
                        .Expression,
                    links,
                    operatorText,
                    state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        part: ArgumentListVisitor
                            .Build(
                                invocation
                                    .ArgumentList,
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
            case ElementAccessExpressionSyntax elementAccess:
            {
                return AppendLinks(
                    elementAccess
                        .Expression,
                    links,
                    operatorText,
                    state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        part: Brackets(
                            elementAccess
                                .ArgumentList,
                            state));
            }
            case PostfixUnaryExpressionSyntax postfixUnary
                when postfixUnary
                    .IsKind(
                        SyntaxKind.SuppressNullableWarningExpression):
            {
                return AppendLinks(
                    postfixUnary
                        .Operand,
                    links,
                    operatorText,
                    state)
                    && AppendPostfixOrLink(
                        links: links,
                        newLink: false,
                        part: new DocText(
                            "!"));
            }
            case ConditionalAccessExpressionSyntax nested:
            {
                return AppendLinks(
                    nested
                        .Expression,
                    links,
                    operatorText,
                    state)
                    && AppendLinks(
                        nested
                            .WhenNotNull,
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

    private static Doc Brackets(
        BracketedArgumentListSyntax argumentList,
        FlattenState state)
        => state.LinksChop
            ? ElementAccessVisitor
                .BuildBracketsAfterChoppedLink(
                    argumentList)
            : ElementAccessVisitor
                .BuildBrackets(
                    argumentList);

    // The comment after the chain's own last token belongs to the caller.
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

    // Carries what the link walk cannot see from one node: the chain's last token, whether
    // its links take lines of their own, and the assignment of a `receiver?.chain = rhs`
    // statement, which Roslyn nests inside the conditional access.
    private sealed class FlattenState
    {
        public SyntaxToken LastToken { get; init; }

        public bool LinksChop { get; init; }

        public AssignmentExpressionSyntax? TailAssignment { get; set; }
    }
}
