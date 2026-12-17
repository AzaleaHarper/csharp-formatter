using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for an argument list, both <see cref="ArgumentListSyntax"/> and
/// <see cref="AttributeArgumentListSyntax"/>: one or more arguments chop one per line
/// with the closing bracket hugging the last, an empty <c>()</c> stays inline (spec § 3).
/// </summary>
/// <remarks>
/// C# allows no trailing comma in an argument list, so the trailing-comma rule
/// (spec § 6) does not apply here or in <see cref="ParameterListVisitor"/>.
/// </remarks>
internal static class ArgumentListVisitor
{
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
    /// Renders an argument list with <paramref name="linePrefix"/> before each chopped
    /// argument: a chain segment passes its chain-dot outdent text so a chopped argument
    /// sits a full level past the <c>.Method(</c> it belongs to.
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

        // A hole below C# 11 must stay on one physical line (CS8967), so no chop there.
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

    // A call whose only argument is an expression-bodied lambda keeps it on the line
    // (spec § 3).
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

    // Flat form is the inline `(x => x.Foo())`; when it overflows, the list chops (spec § 3)
    // and the lambda gets its own flat-or-wrapped choice at its chopped position. A flat
    // interpolation hole allows only the flat form (CS8967).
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
        // C# writes `name: out value`: the name-colon must precede the ref kind or the
        // output stops parsing.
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
            // A single-argument attribute stays inline (spec § 3).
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

    // An atom (a single member access, an argument-free static call) takes one line whole
    // in argument position; a deeper chain breaks per link (spec § 3).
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

    // Identifiers and literals come out flat from ExpressionVisitor anyway; only the
    // member-access and static-call atoms need the flat path forced.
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
        // The grammar gives an attribute argument a `NameColon` or a `NameEquals`, never both.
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

            // In a chain segment the prefix positions only the argument's first line; its
            // own continuation lines must still sit one level past the receiver, not flush
            // with it.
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

                // A `//` comment after the last argument runs to end of line, so the
                // closing bracket must drop to the next line or it is swallowed.
                docList
                    .Add(
                        doc);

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

            docList
                .Add(
                    separatorComments[index]);
        }

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// Renders a list holding nothing but its items: chopped one item a line when its group
    /// breaks, <paramref name="flatText"/> when it does not.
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
    /// Gets the comments on their own lines before a closing bracket, or <see cref="DocEmpty"/>.
    /// </summary>
    internal static Doc CloseLeading(
        SyntaxToken closeBracketToken)
        => CommentVisitor
            .BuildLeading(
                closeBracketToken);

    /// <summary>
    /// True when an argument carries a same-line block-comment label
    /// (<c>/* checkOnly: */ false</c>).
    /// </summary>
    /// <remarks>
    /// Such a list must chop so each label stays glued to its argument: rendered flat,
    /// Roslyn's <c>NormalizeWhitespace</c> forces a line break at every comment. Roslyn
    /// parks the first label on the open paren's trailing trivia and every later one on
    /// its own argument's leading trivia, so both are probed.
    /// </remarks>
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
    /// Gets the comment emitted after the open bracket. A block-comment label for the first
    /// argument is relocated onto that argument by <see cref="RenderArguments"/>, so only a
    /// genuine same-line <c>// note</c> is emitted here.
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
    /// Renders each argument with its same-line block-comment label in front. Roslyn
    /// attaches such a label to the preceding token (the open paren or the comma), not to
    /// the argument, so each argument adopts its own label here.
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
    /// Builds the comment emitted after each item's comma: the item's own trailing comment,
    /// then the comma's. A same-line block comment on the comma is the next item's label,
    /// already emitted by <see cref="RenderArguments{TNode}"/>, so it is excluded here.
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
            // The item's own trailing comment precedes the comma's so comments keep their
            // source order and the round-trip check holds.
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
