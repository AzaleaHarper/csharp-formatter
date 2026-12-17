using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a lambda (spec § 10): <c>=&gt;</c> and the start of the body stay on
/// the parameter line and the body lays out as a <c>return</c> value does (spec § 3,
/// exception 1); a block body goes on the next line one level in; a parameter list too long
/// for its line chops as a method's does, <c>) =&gt;</c> ending the last.
/// </summary>
internal static class LambdaVisitor
{
    public static Doc Build(
        LambdaExpressionSyntax lambda)
    {
        var header
            = Header(
                lambda);

        var headerDoc
            = HeaderDoc(
                header);

        return lambda
            .Body switch
        {
            BlockSyntax block => BuildBlockBodied(
                block,
                headerDoc),
            ExpressionSyntax expression => BuildExpressionBodied(
                expression,
                header,
                headerDoc,
                lambda),
            _ => throw UnsupportedBody(
                lambda),
        };
    }

    /// <summary>
    /// The header text and, for a parenthesized lambda with parameters whose list text ends
    /// the header's and that is not in an interpolation hole, the list to lay out.
    /// </summary>
    private static LambdaHeader Header(
        LambdaExpressionSyntax lambda)
    {
        var text
            = HeaderText(
                lambda);

        if (SemanticContext.InFlatInterpolationHole
            || lambda is not ParenthesizedLambdaExpressionSyntax
            {
                ParameterList:
                {
                    Parameters.Count: > 0
                } parameterList
            })
        {
            return new LambdaHeader(
                LaidOutList: null,
                LaidOutListText: "",
                Text: text);
        }

        var listText
            = ListText(
                parameterList);

        return text
            .EndsWith(
                listText,
                StringComparison.Ordinal)
            ? new LambdaHeader(
                LaidOutList: parameterList,
                LaidOutListText: listText,
                Text: text)
            : new LambdaHeader(
                LaidOutList: null,
                LaidOutListText: "",
                Text: text);
    }

    private static string HeaderText(
        LambdaExpressionSyntax lambda)
    {
        // Cut at the lambda's own arrow token, not at the first `=>` in the text: a default
        // value or an attribute's string before the arrow may hold one
        // (`(string separator = " => ") => ...`).
        var normalized
            = lambda
                .WithoutTrivia()
                .NormalizeSpacing();

        return normalized
            .ToFullString()[..(normalized.ArrowToken.SpanStart - normalized.FullSpan.Start)]
            .Trim();
    }

    private static string ListText(
        ParameterListSyntax parameterList)
        => NormalizedText
            .FlatText(
                parameterList);

    /// <summary>
    /// The header, everything before <c>=&gt;</c>: its text while the line fits; a
    /// parenthesized list too long for it chops as a method's does
    /// (<see cref="ParameterListVisitor"/>), what precedes the list kept on the first line.
    /// </summary>
    private static Doc HeaderDoc(
        LambdaHeader header)
    {
        if (header
                .LaidOutList is null)
        {
            return new DocText(
                header
                    .Text);
        }

        // A list whose text holds a line break (a line comment, a directive) cannot be one
        // line: it takes the chopped form, which keeps each comment where it was and a list
        // with a directive exactly as written.
        return new DocGroup(
            new DocIfBreak(
                WhenBroken: new DocConcat(
                    [
                        new DocText(
                            header
                                .Text[..^header.LaidOutListText.Length]),
                        ParameterListVisitor
                            .Build(
                                header
                                    .LaidOutList),
                    ]),
                WhenFlat: new DocText(
                    header
                        .Text)),
            ShouldBreak: header
                .ListBreaks);
    }

    private static DocConcat BuildBlockBodied(
        BlockSyntax block,
        Doc header)
        // The indent puts the block's braces under `=>`, so a lambda in a chopped argument
        // list never opens `{` to the left of its own line.
        => new DocConcat(
            [
                header,
                new DocText(
                    " =>"),
                new DocIndent(
                    1,
                    BodyDoc(
                        block,
                        static node => BlockVisitor
                            .Build(
                                (BlockSyntax)node))),
            ]);

    private static Doc BuildExpressionBodied(
        ExpressionSyntax expression,
        LambdaHeader header,
        Doc headerDoc,
        LambdaExpressionSyntax lambda)
    {
        // A comment or directive in the parameter list is placed by the list's own layout
        // (HeaderDoc) and one inside the body by the body's; a comment anywhere else
        // (`x /* note */ => body`, `=> // note`) has no place in the laid-out form, so the
        // lambda keeps its one-line text (spec § 3, exception 8). So does a lambda in an
        // interpolation hole kept on one line (exception 9).
        if (SemanticContext.InFlatInterpolationHole
            || !CommentVisitor
                .HasNothingButWhitespaceInside(
                    lambda,
                    header
                        .LaidOutList is { } list
                        ? [
                            list,
                            expression
                        ]
                        : [
                            expression
                        ]))
        {
            return new DocText(
                NormalizedText
                    .SafeFlatText(
                        lambda));
        }

        return new DocConcat(
            [
                headerDoc,
                new DocText(
                    " => "),
                BodyDoc(
                    expression,
                    BuildBody),
            ]);
    }

    // Shared with the lambda's other forms through LambdaBodyDocs; inside a flat interpolation
    // hole the layout depends on that scope, so it is built in place.
    private static Doc BodyDoc(
        SyntaxNode body,
        Func<SyntaxNode, Doc> build)
        => SemanticContext.LambdaBodies is { } bodies
            && !SemanticContext.InFlatInterpolationHole
            ? bodies
                .GetOrBuild(
                    body,
                    build)
            : build(
                body);

    // The body starts on the arrow's line and lays out as a `return` value does (spec § 3,
    // exception 1); the one body the chop-always rule leaves whole is a binary of one
    // operator with shallow operands (spec § 3).
    private static Doc BuildBody(
        SyntaxNode body)
        => body is BinaryExpressionSyntax binary
            && ExpressionWrapping
                .IsSmallLambdaBinary(
                    binary)
            ? BinaryExpressionVisitor
                .BuildWhole(
                    binary)
            : ExpressionVisitor
                .Build(
                    (ExpressionSyntax)body);

    private static NotImplementedException UnsupportedBody(
        LambdaExpressionSyntax lambda)
        => new(
            $"lambda body kind {lambda.Body.GetType().Name} is not supported");

    /// <summary>
    /// A lambda's header, everything before its arrow, and the parameter list it lays out
    /// when it lays one out (<see cref="Header"/>).
    /// </summary>
    private readonly record struct LambdaHeader(
        ParameterListSyntax? LaidOutList,
        string LaidOutListText,
        string Text)
    {
        /// <summary>
        /// True when the list cannot be one line (a line comment, a directive): its text
        /// holds a line break.
        /// </summary>
        public bool ListBreaks
            => LaidOutListText
                .Contains(
                    '\n');
    }
}
