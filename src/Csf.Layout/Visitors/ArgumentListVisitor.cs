using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for an argument list — both <see cref="ArgumentListSyntax"/>
/// (invocations, ctors, <c>this(...)</c>, <c>base(...)</c>) and
/// <see cref="AttributeArgumentListSyntax"/> (attribute usages). Spec § 4.3
/// (chop_always when ≥ 1 argument; empty <c>()</c> stays inline). May 9 spec
/// lock-in: the AttributeArgumentList path applies the SAME chop_always rule,
/// so attribute usages with arguments now chop instead of staying inline.
/// </summary>
/// <remarks>
/// Plan 2 / Task 17. The two argument-list kinds share a single chopper that
/// takes a pre-rendered list of argument <see cref="Doc"/>s and emits them
/// chopped at +1 indent, comma-separated, with the closing <c>)</c> at the end
/// of the last argument's line (not on its own line). C# disallows trailing
/// commas in argument lists, so the spec's trailing-comma rule (§ line 146)
/// does not apply here — same as <see cref="ParameterListVisitor"/>.
///
/// Argument expressions render via <see cref="ExpressionVisitor.Build"/> so
/// nested invocations, lambdas, ternaries etc. all flow through the dispatcher
/// and produce kind-specific layout. The <c>name:</c> / <c>name =</c> / ref-kind
/// prefix is built as a literal text node — none of those tokens have spec
/// layout of their own.
/// </remarks>
internal static class ArgumentListVisitor
{
    /// <summary>The bracket pair of an argument list (and of a method's parameter list).</summary>
    internal static readonly (string Open, string Close) RoundBrackets
        = (
            Open: "(",
            Close: ")");

    internal static readonly (string Open, string Close) AngleBrackets
        = (
            Open: "<",
            Close: ">");

    public static Doc Build(
        ArgumentListSyntax argumentList)
        => Build(argumentList, linePrefix: "");

    /// <summary>
    /// Renders an argument list, prefixing each chopped argument's line with
    /// <paramref name="linePrefix"/> literal text. A chain segment passes the
    /// chain-dot outdent text so a wrapped argument sits a full +1 indent (4 spaces)
    /// past the <c>.Method(</c> it belongs to — Plan 4 Task 24i. An empty prefix
    /// keeps the standard +1-indent chop used everywhere else.
    /// </summary>
    public static Doc Build(
        ArgumentListSyntax argumentList,
        string linePrefix)
    {
        if (argumentList.Arguments.Count == 0)
        {
            return new DocText(
                "()");
        }

        if (IsSingleInlineLambdaArgument(argumentList))
        {
            return BuildSingleInlineLambdaArgument(
                argumentList,
                linePrefix);
        }

        // Inside an interpolation hole that must stay on one line (a hole below C# 11),
        // the chop_always rule would emit hard line breaks and produce CS8967. Render the
        // arguments inline — `(a, b)` — so the hole keeps to a single physical line.
        if (SemanticContext.InFlatInterpolationHole)
        {
            return BuildInlineArguments(
                argumentList.Arguments);
        }

        return BuildChopped(
            argumentDocs: RenderArguments(
                argumentList),
            brackets: RoundBrackets,
            comments: ListComments
                .Of(
                    close: argumentList.CloseParenToken,
                    items: argumentList.Arguments,
                    open: argumentList.OpenParenToken),
            linePrefix: linePrefix);
    }

    /// <summary>
    /// True when the list holds exactly one argument and that argument is a simple
    /// (non-chain-bodied) lambda. Plan 4 Task 24f gap 6: such a list renders inline —
    /// <c>.Where(item =&gt; item &gt; 0)</c> on one line — rather than chopping.
    /// </summary>
    private static bool IsSingleInlineLambdaArgument(
        ArgumentListSyntax argumentList)
        => argumentList
            .Arguments is [

            {
                Expression: LambdaExpressionSyntax lambda
            }
        ]
            && LambdaVisitor
                .IsInlineLambda(
                    lambda)
            && !CommentVisitor
                .HasLeadingCommentOrDirective(
                    argumentList.CloseParenToken)
            && !CommentVisitor
                .HasTrailingComment(
                    argumentList
                        .Arguments[0]);

    /// <summary>
    /// Renders the single-inline-lambda list width-aware (issue #297). The group's flat
    /// form is the gap-6 inline shape — <c>(x =&gt; x.Foo())</c> on one line; when that
    /// overflows the budget the group breaks to the standard § 4.3 chop, and the lambda
    /// itself gets a second flat-or-wrapped choice at its chopped position (inline on
    /// the chopped line when it now fits, else <c>header =&gt;</c> with the body below).
    /// Inside a flat interpolation hole the list must stay on one physical line
    /// (CS8967), so the flat form is returned outright — same reasoning as the
    /// <see cref="SemanticContext.InFlatInterpolationHole"/> branch below.
    /// </summary>
    private static Doc BuildSingleInlineLambdaArgument(
        ArgumentListSyntax argumentList,
        string linePrefix)
    {
        var argument
            = argumentList
                .Arguments[0];

        var inlineList
            = BuildInlineSingleArgument(
                argument);

        if (SemanticContext.InFlatInterpolationHole)
        {
            return inlineList;
        }

        var lambda
            = (LambdaExpressionSyntax)argument
                .Expression;

        DocGroup lambdaChoice
            = new(
                new DocIfBreak(
                    WhenBroken: LambdaVisitor
                        .BuildWrapped(
                            lambda),
                    WhenFlat: LambdaVisitor
                        .Build(
                            lambda)));

        var choppedList
            = BuildChopped(
                argumentDocs: [
                    PrependPrecedingLabel(
                        RenderWithPrefix(
                            argument,
                            lambdaChoice,
                            ArgumentPrefix(
                                argument)),
                        argumentList.OpenParenToken),
                ],
                brackets: RoundBrackets,
                comments: ListComments
                    .Of(
                        close: argumentList.CloseParenToken,
                        items: argumentList.Arguments,
                        open: argumentList.OpenParenToken),
                linePrefix: linePrefix);

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: choppedList,
                WhenFlat: inlineList));
    }

    private static DocConcat BuildInlineSingleArgument(
        ArgumentSyntax argument)
        => new DocConcat(
            [
                new DocText(
                    "("),
                RenderArgument(
                    argument),
                new DocText(
                    ")"),
            ]);

    private static DocConcat BuildInlineArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        List<Doc> docList
            = new(
                arguments.Count * 2 + 1)
            {
                new DocText(
                    "("),
            };

        for (
            var index = 0;
            index < arguments.Count;
            index++)
        {
            if (index > 0)
            {
                docList
                    .Add(
                        new DocText(
                            ", "));
            }

            docList
                .Add(
                    RenderArgument(
                        arguments[index]));
        }

        docList
            .Add(
                new DocText(
                    ")"));

        return new DocConcat(
            docList);
    }

    private static List<Doc> RenderArguments(
        ArgumentListSyntax argumentList)
        => RenderArguments(
            argumentList.Arguments,
            argumentList.OpenParenToken,
            RenderArgument);

    private static Doc RenderArgument(
        ArgumentSyntax argument)
        => RenderWithPrefix(
            argument,
            argument.Expression,
            ArgumentPrefix(
                argument));

    private static string ArgumentPrefix(
        ArgumentSyntax argument)
    {
        // `name: ` for named args, `ref `/`out `/`in `/`scoped ref ` for ref-kinds.
        // Either, both, or neither may appear. The C# syntax orders them
        // `name: out value` — NameColon FIRST, then RefKindKeyword — so the prefix
        // must concatenate in that order or the output stops parsing.
        // `.Text` rather than `.ValueText` preserves a leading `@` escape for an
        // identifier that collides with a C# keyword (e.g. a parameter named
        // `@implicit`). The ref-kind keyword has no `@` form so either works there.
        var nameColon
            = argument
                .NameColon is null
                ? ""
                : NameColonPrefix(
                    argument.NameColon);

        var refKind
            = argument
                .RefKindKeyword
                .IsKind(
                    SyntaxKind.None)
                ? ""
                : $"{argument
                    .RefKindKeyword
                    .ValueText} ";

        return $"{nameColon}{refKind}";
    }

    public static Doc Build(
        AttributeArgumentListSyntax argumentList)
    {
        if (argumentList.Arguments.Count == 0)
        {
            return new DocText(
                "()");
        }

        if (argumentList.Arguments.Count == 1)
        {
            // A single-argument attribute stays inline (#305 ruling,
            // 2026-08-28): `[Collection("ActiveWorkspace")]` chopped to two
            // lines carried no information — the chop_always >= 1 rule keeps
            // to attribute lists with 2+ arguments.
            // The argument's own same-line comment goes before the `)`, which a `//` comment
            // moves to the next line.
            return new DocConcat(
                [
                    new DocText(
                        $"({NormalizedText
                            .SafeFlatText(
                                argumentList
                                    .Arguments[0])}"),
                    CommentVisitor
                        .TrailingCommentsBeforeCloser(
                            argumentList.Arguments[0].GetLastToken()),
                    new DocText(
                        ")"),
                ]);
        }

        return BuildChopped(
            argumentDocs: RenderArguments(
                argumentList.Arguments,
                argumentList.OpenParenToken,
                RenderAttributeArgument),
            brackets: RoundBrackets,
            comments: ListComments
                .Of(
                    close: argumentList.CloseParenToken,
                    items: argumentList.Arguments,
                    open: argumentList.OpenParenToken),
            linePrefix: "");
    }

    private static Doc RenderAttributeArgument(
        AttributeArgumentSyntax argument)
        => RenderWithPrefix(
            argument,
            argument.Expression,
            AttributeArgumentPrefix(
                argument));

    private static DocConcat RenderWithPrefix(
        SyntaxNode argument,
        ExpressionSyntax expression,
        string prefix)
        => RenderWithPrefix(
            argument,
            BuildArgumentExpression(
                expression),
            prefix);

    private static DocConcat RenderWithPrefix(
        SyntaxNode argument,
        Doc expressionDoc,
        string prefix)
    {
        // An own-line comment above an argument (`// note\n2`) is parked in the
        // argument node's leading trivia — emit it on its own line(s) above the
        // argument so it survives the round-trip. An INLINE block-comment label that
        // sat on the same line as its argument (`/* checkOnly: */ false`) is emitted
        // inline, immediately before the argument, by BuildArgumentLeading.
        var leadingComment
            = CommentVisitor
                .BuildArgumentLeading(
                    argument);

        if (prefix.Length == 0)
        {
            return new DocConcat(
                [
                    leadingComment,
                    expressionDoc
                ]);
        }

        return new DocConcat(
            [
                leadingComment,
                new DocText(
                    prefix),
                expressionDoc
            ]);
    }

    /// <summary>
    /// An argument's expression Doc. A SINGLE accessor (`parameter.value` — one
    /// member-access link off a non-chain receiver) renders inline in argument
    /// position (#305 ruling, 2026-08-28: "parameter.value shouldn't wrap but
    /// parameter.value1.value2 should"); deeper chains keep the standard
    /// per-link chop. Everything else routes through <see cref="ExpressionVisitor"/>
    /// unchanged.
    /// </summary>
    private static Doc BuildArgumentExpression(
        ExpressionSyntax expression)
        => IsArgumentAtom(
            expression)
            ? new DocText(
                NormalizedText
                    .SafeFlatText(
                        expression))
            : ExpressionVisitor
                .Build(
                    expression);

    /// <summary>
    /// Argument-position atoms delegate to the shared value-atom set
    /// (#305 rulings, 2026-08-28) — bare identifiers/literals route through
    /// <see cref="ExpressionVisitor"/> anyway, so only the accessor/static-call
    /// shapes change hands here.
    /// </summary>
    private static bool IsArgumentAtom(
        ExpressionSyntax expression)
        => expression is MemberAccessExpressionSyntax
            or InvocationExpressionSyntax
            && ExpressionWrapping
                .IsValueAtom(
                    expression);

    private static string AttributeArgumentPrefix(
        AttributeArgumentSyntax argument)
    {
        // Attribute args have either `NameColon` (positional named: `name: value`)
        // or `NameEquals` (property/field: `Name = value`), but never both.
        if (argument
                .NameEquals is not null)
        {
            return $"{argument
                .NameEquals
                .Name
                .Identifier
                .Text} = ";
        }

        if (argument
                .NameColon is not null)
        {
            return NameColonPrefix(
                argument.NameColon);
        }

        return "";
    }

    // `name: ` — `.Text` rather than `.ValueText` keeps a leading `@` on an identifier that
    // collides with a keyword (`@implicit: value`).
    private static string NameColonPrefix(
        NameColonSyntax nameColon)
        => $"{nameColon.Name.Identifier.Text}: ";

    /// <summary>
    /// <see cref="BuildChopped(List{Doc}, ValueTuple{string, string}, Doc, string, Doc, IReadOnlyList{Doc})"/>
    /// with the list's comments gathered by <see cref="ListComments.Of"/>.
    /// </summary>
    internal static DocConcat BuildChopped(
        List<Doc> argumentDocs,
        (string Open, string Close) brackets,
        in ListComments comments,
        string linePrefix)
        => BuildChopped(
            argumentDocs: argumentDocs,
            brackets: brackets,
            closeLeading: comments.CloseLeading,
            linePrefix: linePrefix,
            openParenTrailing: comments.OpenTrailing,
            separatorComments: comments.Separators);

    /// <summary>
    /// Chops a bracketed, comma-separated list one item per line. Shared by argument lists
    /// and <see cref="ParameterListVisitor"/>, so a comment sits in the same place in both:
    /// after the open bracket, above an item, after an item's comma, after the last item,
    /// or on its own line before the closing bracket (<paramref name="closeLeading"/>).
    /// </summary>
    internal static DocConcat BuildChopped(
        List<Doc> argumentDocs,
        (string Open, string Close) brackets,
        Doc closeLeading,
        string linePrefix,
        Doc openParenTrailing,
        IReadOnlyList<Doc> separatorComments)
    {
        // Shape: `(\n    arg1,\n    arg2,\n    argN)` — open paren, then each
        // argument on its own hard line at +1 indent, with `,` after every arg
        // except the last and `)` glued to the last arg's line. Inside a chain
        // segment `linePrefix` carries the chain-dot outdent text so each wrapped
        // argument sits a full +1 indent past the segment's `.Method(`.
        //
        // `openParenTrailing` carries any same-line `// note` parked on the
        // OpenParenToken's trailing trivia: `new T( // label\n    arg)`. Without
        // emitting it the comment is silently dropped and round-trip fails.
        List<Doc> docList
            = new(
                argumentDocs.Count * 3 + 2)
            {
                new DocText(
                    brackets.Open),
                openParenTrailing,
                new DocIndent(
                    1,
                    BuildChoppedItems(
                        argumentDocs,
                        brackets.Close,
                        closeLeading,
                        linePrefix,
                        separatorComments)),
            };

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildChoppedItems(
        List<Doc> argumentDocs,
        string closeBracket,
        Doc closeLeading,
        string linePrefix,
        IReadOnlyList<Doc> separatorComments)
    {
        List<Doc> docList
            = new(
                argumentDocs.Count * 5 + 1);

        for (
            var index = 0;
            index < argumentDocs.Count;
            index++)
        {
            var isLast
                = index
                    == argumentDocs.Count - 1;

            docList
                .Add(
                    DocLine.Hard);

            if (linePrefix.Length > 0)
            {
                docList
                    .Add(
                        new DocText(
                            linePrefix));
            }

            // Inside a chain segment's argument list (linePrefix set), wrap the argument
            // so its OWN wrapped continuation lines indent one level past the receiver —
            // a `holder.Id` arg renders `holder` then `.Id` a further +4 in, not flush
            // with the receiver. The linePrefix above still positions the receiver's
            // first line; the indent only affects the argument's continuation lines.
            docList
                .Add(
                    linePrefix.Length > 0
                        ? new DocIndent(
                            1,
                            argumentDocs[index])
                        : argumentDocs[index]);

            if (isLast)
            {
                var doc
                    = separatorComments[index];

                // The last argument's own same-line trailing comment is emitted
                // INSIDE the parens, after the arg, on the same line — and the
                // closing `)` then drops to the next line because the comment
                // consumes everything to end-of-line. Without the line break
                // `arg // note)` would parse with `)` inside the comment.
                docList
                    .Add(
                        doc);

                // A comment on its own line before the closing bracket (`2\n    // note\n)`)
                // is parked on the bracket's leading trivia: it goes below the last item,
                // and the bracket follows on the next line (each comment ends its line).
                if (closeLeading is not DocEmpty)
                {
                    docList
                        .Add(
                            DocLine.Hard);

                    docList
                        .Add(
                            closeLeading);
                }
                else if (doc is not DocEmpty)
                {
                    docList
                        .Add(
                            DocLine.Hard);
                }

                docList
                    .Add(
                        new DocText(
                            closeBracket));

                continue;
            }

            docList
                .Add(
                    new DocText(
                        ","));

            // A `// note` stranded after this argument's comma is parked on the
            // separator's trailing trivia — emit it after the `,` on the same line.
            docList
                .Add(
                    separatorComments[index]);
        }

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// A list holding nothing but its items: chopped one item a line
    /// (<see cref="BuildChopped"/>) when its group breaks, <paramref name="flatText"/> when
    /// it does not. There is no comment to carry, nothing after the open bracket and no
    /// line prefix, so the separator comments are one empty doc per item.
    /// </summary>
    internal static DocGroup ChoppedOrFlat(
        List<Doc> itemDocs,
        (string Open, string Close) brackets,
        string flatText)
        => new DocGroup(
            new DocIfBreak(
                WhenBroken: BuildChopped(
                    argumentDocs: itemDocs,
                    brackets: brackets,
                    closeLeading: DocEmpty.Instance,
                    linePrefix: "",
                    openParenTrailing: DocEmpty.Instance,
                    separatorComments: NoSeparatorComments(
                        itemDocs.Count)),
                WhenFlat: new DocText(
                    flatText)));

    private static Doc[] NoSeparatorComments(
        int count)
    {
        var none
            = new Doc[count];

        Array
            .Fill(
                none,
                DocEmpty.Instance);

        return none;
    }

    /// <summary>
    /// The comments on their own lines before a closing bracket (<c>2\n    // note\n)</c>),
    /// parked on the bracket's leading trivia; <see cref="DocEmpty"/> when there are none.
    /// Each comment ends its own line, so the bracket follows on the next.
    /// </summary>
    internal static Doc CloseLeading(
        SyntaxToken closeBracketToken)
        => CommentVisitor
            .BuildLeading(
                closeBracketToken);

    /// <summary>
    /// True when any argument carries an inline block-comment label on the same line as
    /// its value — the <c>/* checkOnly: */ false</c> idiom for documenting positional
    /// arguments. The first argument's label is parked on the open-paren's trailing trivia
    /// (<c>( /* x: */ first</c>), every later argument's on its own leading trivia, so both
    /// are probed. Such a list must chop one argument per line (all-or-nothing) so each
    /// label stays glued to its argument; rendering it inline forces a hard line break at
    /// every comment (Roslyn's NormalizeWhitespace) and mangles the output. The unified
    /// wrapping predicate (<see cref="ExpressionWrapping.Wraps"/>) consults this so a
    /// flat-path context (an <c>=&gt;</c> body, a <c>return</c>, a lambda body) routes the
    /// call into the chopper instead of the flat renderer.
    /// </summary>
    public static bool HasInlineCommentLabeledArguments(
        ArgumentListSyntax argumentList)
        => CommentVisitor
            .HasInlineTrailingBlockComment(
                argumentList.OpenParenToken)
            || argumentList
                .Arguments
                .Any(
                    static argument =>
                        CommentVisitor
                            .HasInlineLeadingBlockComment(
                                argument));

    /// <summary>
    /// The Doc emitted immediately after the open <c>(</c>. An inline block-comment label
    /// for the first argument (<c>( /* x: */ first</c>) is NOT emitted here — it is
    /// relocated onto the first argument by <see cref="RenderArguments"/> — so this
    /// returns <see cref="DocEmpty"/> in that case. A genuine same-line <c>// note</c>
    /// trailing the open paren (<c>new T( // note</c>) stays put.
    /// </summary>
    internal static Doc OpenParenTrailing(
        SyntaxToken openParenToken)
        => CommentVisitor
            .HasInlineTrailingBlockComment(
                openParenToken)
            ? DocEmpty.Instance
            : CommentVisitor
                .BuildTrailing(
                    openParenToken);

    /// <summary>
    /// Renders each argument, prepending any inline block-comment label that Roslyn parks
    /// on the token PRECEDING it on the same line: the open-paren for the first argument
    /// (<c>( /* x: */ first</c>) and the preceding comma for every later one
    /// (<c>first, /* y: */ second</c>). Roslyn attaches a same-line label to that
    /// preceding token, not to the argument, so each argument adopts its own label here.
    /// A label that follows a newline is already on the argument's own leading trivia and
    /// is rendered by <see cref="RenderArgument"/>.
    /// </summary>
    internal static List<Doc> RenderArguments<TNode>(
        SeparatedSyntaxList<TNode> arguments,
        SyntaxToken openParenToken,
        Func<TNode, Doc> renderArgument)
        where TNode : SyntaxNode
    {
        List<Doc> argumentDocs
            = new(
                arguments.Count);

        for (
            var index = 0;
            index < arguments.Count;
            index++)
        {
            argumentDocs
                .Add(
                    PrependPrecedingLabel(
                        renderArgument(
                            arguments[index]),
                        PrecedingToken(
                            arguments,
                            index,
                            openParenToken)));
        }

        return argumentDocs;
    }

    private static Doc PrependPrecedingLabel(
        Doc argumentDoc,
        SyntaxToken precedingToken)
    {
        var doc
            = CommentVisitor
                .BuildInlineLabelFromTrailing(
                    precedingToken);

        if (doc is DocEmpty)
        {
            return argumentDoc;
        }

        return new DocConcat(
            [
                doc,
                argumentDoc,
            ]);
    }

    // The token whose trailing trivia carries a same-line inline label for argument
    // `index`: the open paren for the first argument, otherwise the comma before it.
    private static SyntaxToken PrecedingToken<TNode>(
        SeparatedSyntaxList<TNode> arguments,
        int index,
        SyntaxToken openParenToken)
        where TNode : SyntaxNode
        => index == 0
            ? openParenToken
            : arguments
                .GetSeparator(
                    index - 1);

    /// <summary>
    /// Builds the per-argument trailing comment Docs: a <c>// note</c> stranded
    /// between an argument's <c>,</c> and the next argument is parked on the
    /// separator comma's trailing trivia, and a comment between an argument and its
    /// comma on the argument's own trailing trivia; both render after the comma.
    /// The LAST argument has no following separator, so its <c>// note</c> sits on
    /// the argument's own trailing trivia instead — checked as a fallback. Missing/comment-less slots are
    /// <see cref="DocEmpty"/>.
    /// <para>
    /// A same-line inline block comment on the comma (<c>first, /* y: */ second</c>) is
    /// the NEXT argument's label, relocated onto it by <see cref="RenderArguments{TNode}"/>;
    /// it is excluded here so it is not also emitted after the comma.
    /// </para>
    /// </summary>
    internal static Doc[] SeparatorComments<TNode>(
        SeparatedSyntaxList<TNode> nodes)
        where TNode : SyntaxNode
    {
        var comments
            = new Doc[nodes.Count];

        for (
            var index = 0;
            index < nodes.Count;
            index++)
        {
            // A comment between an item and its comma (`a /* x */, b`, or `a // x` with the
            // comma on the next line, the shape a parameter reorder leaves) is the item's
            // own trailing trivia: it goes after the comma, ahead of any comment the comma
            // itself carries. Comments keep their order, so the round-trip check holds.
            comments[index]
                = index < nodes.SeparatorCount
                    ? new DocConcat(
                        [
                            CommentVisitor
                                .BuildTrailing(
                                    nodes[index]),
                            CommentVisitor
                                .BuildTrailingExcludingInlineBlock(
                                    nodes
                                        .GetSeparator(
                                            index)),
                        ])
                    : CommentVisitor
                        .BuildTrailing(
                            nodes[index]);
        }

        return comments;
    }

    /// <summary>
    /// The comments a chopped list carries besides its items, in the order
    /// <see cref="BuildChopped(List{Doc}, ValueTuple{string, string}, Doc, string, Doc, IReadOnlyList{Doc})"/>
    /// takes them: before the closing bracket (<see cref="ArgumentListVisitor.CloseLeading"/>),
    /// after the opening one (<see cref="ArgumentListVisitor.OpenParenTrailing"/>) and after
    /// each item (<see cref="ArgumentListVisitor.SeparatorComments{TNode}"/>).
    /// </summary>
    internal readonly record struct ListComments(
        Doc CloseLeading,
        Doc OpenTrailing,
        Doc[] Separators)
    {
        public static ListComments Of<TNode>(
            SyntaxToken close,
            SeparatedSyntaxList<TNode> items,
            SyntaxToken open)
            where TNode : SyntaxNode
            => new(
                CloseLeading: ArgumentListVisitor
                    .CloseLeading(
                        close),
                OpenTrailing: ArgumentListVisitor
                    .OpenParenTrailing(
                        open),
                Separators: ArgumentListVisitor
                    .SeparatorComments(
                        items));
    }
}
