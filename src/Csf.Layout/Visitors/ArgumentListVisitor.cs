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
/// (spec § 12) does not apply here or in <see cref="ParameterListVisitor"/>.
/// </remarks>
internal static class ArgumentListVisitor
{
    internal static readonly (string Open, string Close) RoundBrackets
        = (Open: "(",
           Close: ")");

    internal static readonly (string Open, string Close) AngleBrackets
        = (Open: "<",
           Close: ">");

    internal static readonly (string Open, string Close) SquareBrackets
        = (Open: "[",
           Close: "]");

    public static Doc Build(
        ArgumentListSyntax argumentList)
        => Build(
            argumentList,
            linePrefix: "");

    /// <summary>
    /// Renders an argument list with <paramref name="linePrefix"/> before each chopped
    /// argument: a chain segment passes its chain-dot outdent text so a chopped argument
    /// sits a full level past the <c>.Method(</c> it belongs to.
    /// </summary>
    public static Doc Build(
        ArgumentListSyntax argumentList,
        string linePrefix)
    {
        if (argumentList
            .Arguments
            .Count
            == 0)
        {
            return new DocText(
                "()");
        }

        // A hole below C# 11 must stay on one physical line (CS8967), so no chop there.
        if (SemanticContext.InFlatInterpolationHole)
        {
            return BuildInlineArguments(
                argumentList.Arguments);
        }

        var chopped
            = BuildChopped(
                argumentDocs: RenderArguments(
                    argumentList),
                brackets: RoundBrackets,
                comments: ListComments.Of(
                    close: argumentList.CloseParenToken,
                    items: argumentList.Arguments,
                    open: argumentList.OpenParenToken),
                linePrefix: linePrefix);

        // A lone lambda with an atom body reads as one fact (`.Select(x => x.Name)`): it
        // stays beside `(` while that line fits in the width, what follows `)` counted, and
        // past it chops as any argument does (spec § 3, exception 9).
        return IsSoleAtomLambda(
            argumentList)
            ? new DocGroup(
                new DocIfBreak(
                    WhenBroken: chopped,
                    WhenFlat: BuildInlineArguments(
                        argumentList.Arguments)))
            : chopped;
    }

    private static DocConcat BuildInlineArguments(
        SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        List<Doc> docList
            = new(
                arguments.Count * 2
                    + 1)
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

    private static bool IsSoleAtomLambda(
        ArgumentListSyntax argumentList)
        => argumentList
            .Arguments
            .Count
        == 1
        && argumentList
            .Arguments[0]
            .Expression is LambdaExpressionSyntax lambda
        && IsAtomLambda(
            lambda)
        && !argumentList
            .DescendantTrivia()
            .Any(
                trivia => CommentTrivia.IsAny(
                    trivia)
                    || trivia.IsDirective);

    // At most one parameter, as a list of two or more hugs its parentheses over lines of
    // its own (§ 3), and nothing on the lambda or its parameter beyond a type and a
    // modifier. A body token spanning lines (a verbatim or raw string) keeps its own line.
    private static bool IsAtomLambda(
        LambdaExpressionSyntax lambda)
        => lambda is
        {
            AttributeLists.Count: 0,
            ExpressionBody: { } body,
        }
        && lambda switch
        {
            SimpleLambdaExpressionSyntax => true,
            ParenthesizedLambdaExpressionSyntax
            {
                ReturnType: null,
                ParameterList.Parameters: var parameters,
            } => parameters.Count <= 1
                && parameters
                    .All(
                        parameter => parameter
                            .AttributeLists
                            .Count
                            == 0
                            && parameter.Default is null),
            _ => false,
        }
        && Atoms.IsAtom(
            body)
        && !body
            .DescendantTokens()
            .Any(
                token => token
                    .Text
                    .Contains(
                        '\n'));

    public static Doc Build(
        AttributeArgumentListSyntax argumentList)
    {
        if (argumentList
            .Arguments
            .Count
            == 0)
        {
            return new DocText(
                "()");
        }

        // A single atom argument stays inline (spec § 3, exception 2); one with parts (an
        // initializer, a collection) breaks as a call's would.
        if (argumentList
            .Arguments
            .Count
            == 1
            && Atoms.IsAtom(
                argumentList
                    .Arguments[0]
                    .Expression))
        {
            return new DocConcat(
                [
                    new DocText(
                        $"({NormalizedText.SafeFlatText(
                            argumentList.Arguments[0])}"),
                    CommentVisitor.TrailingCommentsBeforeCloser(
                        argumentList
                            .Arguments[0]
                            .GetLastToken()),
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
            comments: ListComments.Of(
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

    private static string AttributeArgumentPrefix(
        AttributeArgumentSyntax argument)
    {
        // The grammar gives an attribute argument a `NameColon` or a `NameEquals`, never both.
        if (argument.NameEquals is not null)
        {
            return $"{argument
                .NameEquals
                .Name
                .Identifier
                .Text} = ";
        }

        if (argument.NameColon is not null)
        {
            return NameColonPrefix(
                argument.NameColon);
        }

        return "";
    }

    /// <summary>
    /// <see cref="BuildChopped(List{Doc}, ValueTuple{string, string}, Doc, string, Doc, IReadOnlyList{Doc}, Doc?)"/>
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
        IReadOnlyList<Doc> separatorComments,
        Doc? afterClose = null)
    {
        List<Doc> docList
            = new(
                argumentDocs.Count * 3
                    + 2)
            {
                new DocText(
                    brackets.Open),
                openParenTrailing,
                new DocIndent(
                    1,
                    BuildChoppedItems(
                        afterClose: afterClose,
                        argumentDocs: argumentDocs,
                        closeBracket: brackets.Close,
                        closeLeading: closeLeading,
                        linePrefix: linePrefix,
                        separatorComments: separatorComments)),
            };

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// Chops a list hugged to its brackets (spec § 3): the first item on the open bracket's
    /// line, each later one on a line of its own lined up with it, one column inside the
    /// bracket, the closing bracket hugging the last; a lambda's parameter list and a tuple
    /// take this form. Where lining up under a bracket far to the right would run a line past
    /// the width and the list chopped as an argument list is
    /// (<see cref="BuildChopped(List{Doc}, ValueTuple{string, string}, Doc, string, Doc, IReadOnlyList{Doc}, Doc?)"/>)
    /// fits, the list takes that form (<see cref="DocFirstFit"/>, spec § 2). So it does,
    /// always, with a comment after the open bracket or above the first item, after the last
    /// item or before the closing bracket: such a comment has no place beside a bracket an
    /// item shares. A comment between items keeps its place in either form.
    /// <paramref name="afterClose"/> follows the closing bracket in the list's own frame, so
    /// a lambda's body continues one level in from the line its <c>) =&gt;</c> ends.
    /// </summary>
    internal static Doc BuildHuggedOrChopped(
        List<Doc> argumentDocs,
        (string Open, string Close) brackets,
        Doc closeLeading,
        bool commentAtOpen,
        Doc openParenTrailing,
        IReadOnlyList<Doc> separatorComments,
        Doc afterClose)
    {
        var chopped
            = BuildChopped(
                afterClose: afterClose,
                argumentDocs: argumentDocs,
                brackets: brackets,
                closeLeading: closeLeading,
                linePrefix: "",
                openParenTrailing: openParenTrailing,
                separatorComments: separatorComments);

        if (commentAtOpen
            || openParenTrailing is not DocEmpty
            || closeLeading is not DocEmpty
            || separatorComments[^1] is not DocEmpty)
        {
            return chopped;
        }

        return new DocFirstFit(
            Preferred: new DocConcat(
                [
                    new DocText(
                        brackets.Open),
                    new DocAlign(
                        BuildChoppedItems(
                            afterClose: afterClose,
                            argumentDocs: argumentDocs,
                            closeBracket: brackets.Close,
                            closeLeading: DocEmpty.Instance,
                            firstOnOpenLine: true,
                            linePrefix: "",
                            separatorComments: separatorComments)),
                ]),
            Fallback: chopped);
    }

    private static DocConcat BuildChoppedItems(
        List<Doc> argumentDocs,
        string closeBracket,
        Doc closeLeading,
        string linePrefix,
        IReadOnlyList<Doc> separatorComments,
        Doc? afterClose = null,
        bool firstOnOpenLine = false)
    {
        List<Doc> docList
            = new(
                argumentDocs.Count * 5
                    + 1);

        for (
            var index = 0;
            index < argumentDocs.Count;
            index++)
        {
            var isLast
                = index
                == argumentDocs.Count - 1;

            if (index > 0
                || !firstOnOpenLine)
            {
                docList
                    .Add(
                        DocLine.Hard);
            }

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

                if (afterClose is not null)
                {
                    docList
                        .Add(
                            afterClose);
                }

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

        Array.Fill(
            none,
            DocEmpty.Instance);

        return none;
    }

    /// <summary>
    /// Gets the comments on their own lines before a closing bracket, or <see cref="DocEmpty"/>.
    /// </summary>
    internal static Doc CloseLeading(
        SyntaxToken closeBracketToken)
        => CommentVisitor.BuildLeading(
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
        => CommentVisitor.HasInlineTrailingBlockComment(
            argumentList.OpenParenToken)
        || argumentList
            .Arguments
            .Any(
                static argument => CommentVisitor.HasInlineLeadingBlockComment(
                    argument));

    /// <summary>
    /// Gets the comment emitted after the open bracket. A block-comment label for the first
    /// argument is relocated onto that argument by <see cref="RenderArguments"/>, so only a
    /// genuine same-line <c>// note</c> is emitted here.
    /// </summary>
    internal static Doc OpenParenTrailing(
        SyntaxToken openParenToken)
        => CommentVisitor.HasInlineTrailingBlockComment(
            openParenToken)
        ? DocEmpty.Instance
        : CommentVisitor.BuildTrailing(
            openParenToken);

    /// <summary>
    /// One argument as it lays out anywhere: its name-colon and ref kind, then its
    /// expression; <see cref="ElementAccessVisitor"/> renders an index with it.
    /// </summary>
    internal static Doc RenderArgument(
        ArgumentSyntax argument)
        => RenderWithPrefix(
            argument,
            argument.Expression,
            ArgumentPrefix(
                argument));

    // Every argument lays out as the same expression does anywhere (spec § 3).
    private static DocConcat RenderWithPrefix(
        SyntaxNode argument,
        ExpressionSyntax expression,
        string prefix)
        => RenderWithPrefix(
            argument,
            ExpressionVisitor.Build(
                expression),
            prefix);

    private static DocConcat RenderWithPrefix(
        SyntaxNode argument,
        Doc expressionDoc,
        string prefix)
    {
        var leadingComment
            = CommentVisitor.BuildArgumentLeading(
                argument);

        if (prefix.Length == 0)
        {
            return new DocConcat(
                [
                    leadingComment,
                    expressionDoc,
                ]);
        }

        return new DocConcat(
            [
                leadingComment,
                new DocText(
                    prefix),
                expressionDoc,
            ]);
    }

    private static string ArgumentPrefix(
        ArgumentSyntax argument)
    {
        // C# writes `name: out value`: the name-colon must precede the ref kind or the
        // output stops parsing.
        var nameColon
            = argument.NameColon is null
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

    // `name: ` — `.Text` rather than `.ValueText` keeps a leading `@` on an identifier that
    // collides with a keyword (`@implicit: value`).
    private static string NameColonPrefix(
        NameColonSyntax nameColon)
        => $"{nameColon.Name.Identifier.Text}: ";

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
                    new DocConcat(
                        [
                            PrependPrecedingLabel(
                                renderArgument(
                                    arguments[index]),
                                PrecedingToken(
                                    arguments,
                                    index,
                                    openParenToken)),
                            CommentVisitor.BuildItemBlockComments(
                                arguments[index]),
                        ]));
        }

        return argumentDocs;
    }

    private static Doc PrependPrecedingLabel(
        Doc argumentDoc,
        SyntaxToken precedingToken)
    {
        var doc
            = CommentVisitor.BuildInlineLabelFromTrailing(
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
    /// Builds the comment emitted after each item's comma: the item's own <c>//</c> comment,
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
            // The item's own `//` comment precedes the comma's so comments keep their source
            // order and the round-trip check holds; its block comments are already written
            // before the comma (RenderArguments).
            comments[index]
                = index < nodes.SeparatorCount
                ? new DocConcat(
                    [
                        CommentVisitor.BuildItemLineComments(
                            nodes[index]),
                        CommentVisitor.BuildTrailingExcludingInlineBlock(
                            nodes
                                .GetSeparator(
                                    index)),
                    ])
                : CommentVisitor.BuildItemLineComments(
                    nodes[index]);
        }

        return comments;
    }

    /// <summary>
    /// The comments a chopped list carries besides its items, in the order
    /// <see cref="BuildChopped(List{Doc}, ValueTuple{string, string}, Doc, string, Doc, IReadOnlyList{Doc}, Doc?)"/>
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
                CloseLeading: ArgumentListVisitor.CloseLeading(
                    close),
                OpenTrailing: ArgumentListVisitor.OpenParenTrailing(
                    open),
                Separators: ArgumentListVisitor.SeparatorComments(
                    items));
    }
}
