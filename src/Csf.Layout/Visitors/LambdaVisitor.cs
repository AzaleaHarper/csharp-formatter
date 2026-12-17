using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a lambda (spec § 10): <c>=&gt;</c> ends its line; an expression body
/// stays on that line while it fits and otherwise goes on the next line one level in, as a
/// block body always does; a parameter list too long for its line chops as a method's does,
/// <c>) =&gt;</c> ending the last.
/// </summary>
internal static class LambdaVisitor
{
    public static Doc Build(
        LambdaExpressionSyntax lambda)
    {
        var header
            = Header(
                lambda);

        return BuildForBody(
            header,
            HeaderDoc(
                header),
            lambda);
    }

    private static Doc BuildForBody(
        LambdaHeader header,
        Doc headerDoc,
        LambdaExpressionSyntax lambda)
    {
        var cSharpSyntaxNode
            = lambda
                .Body;

        if (cSharpSyntaxNode is BlockSyntax block)
        {
            return BuildBlockBodied(
                block,
                headerDoc);
        }

        if (cSharpSyntaxNode is not ExpressionSyntax expression)
        {
            throw UnsupportedBody(
                lambda);
        }

        if (ExpressionWrapping.WrapsAsLambdaBody(expression))
        {
            return BuildExpressionBodied(
                expression,
                headerDoc);
        }

        // A comment or directive in the parameter list alone is placed by the list's own
        // layout (HeaderDoc). Any other comment inside keeps the inline form, which the
        // wrapped form could not place, and so does an inline form that already spans lines
        // (a verbatim string's break): the fit test cannot pass over it, so a group would
        // always break.
        var inline
            = BuildInline(
                lambda);

        if (SemanticContext.InFlatInterpolationHole)
        {
            return inline;
        }

        var listBreaks
            = false;

        if (!CommentVisitor
            .HasNothingButWhitespaceInside(
                lambda))
        {
            if (header.LaidOutList is null
                || !CommentVisitor
                    .HasNothingButWhitespaceInside(
                        except: header.LaidOutList,
                        node: lambda))
            {
                return inline;
            }

            listBreaks
                = header
                    .ListBreaks;
        }

        if (!listBreaks
            && inline
                .Value
                .Contains(
                    '\n'))
        {
            return inline;
        }

        return new DocGroup(
            new DocIfBreak(
                WhenBroken: BuildExpressionBodied(
                    expression,
                    headerDoc),
                WhenFlat: inline),
            ShouldBreak: listBreaks);
    }

    private static DocText BuildInline(
        LambdaExpressionSyntax lambda)
        => new DocText(
            NormalizedText
                .SafeFlatText(
                    lambda));

    /// <summary>
    /// The wrapped form regardless of the inline rule: the fallback an inline-eligible lambda
    /// in argument position needs when its flat form overflows, which the caller puts behind
    /// a <see cref="DocIfBreak"/>.
    /// </summary>
    public static Doc BuildWrapped(
        LambdaExpressionSyntax lambda)
        => BuildForBodyWrapped(
            HeaderDoc(
                Header(
                    lambda)),
            lambda);

    private static DocConcat BuildForBodyWrapped(
        Doc header,
        LambdaExpressionSyntax lambda)
        => lambda
            .Body switch
        {
            BlockSyntax block => BuildBlockBodied(
                block,
                header),
            ExpressionSyntax expression => BuildExpressionBodied(
                expression,
                header),
            _ => throw UnsupportedBody(lambda),
        };

    private static DocConcat BuildBlockBodied(
        BlockSyntax block,
        Doc header)
        // The indent puts the block's braces under `=>`, so a lambda in a chopped argument
        // list never opens `{` to the left of its own line.
        => new DocConcat(
            [
                HeaderAndArrow(
                    header),
                new DocIndent(
                    1,
                    BodyDoc(
                        block,
                        static node => BlockVisitor.Build((BlockSyntax)node))),
            ]);

    private static DocConcat BuildExpressionBodied(
        ExpressionSyntax expression,
        Doc header)
    {
        // A wrapping binary body brings its own leading hard line and +1 indent
        // (BinaryExpressionVisitor.Build), so it glues onto the header; adding the usual hard
        // line as well would leave a blank line after `=>`. A chain with a leading comment the
        // wrapped form cannot place keeps the flat body path, where NormalizeWhitespace
        // preserves the comment.
        if (expression is BinaryExpressionSyntax binary
            && ExpressionWrapping
                .Wraps(
                    binary)
            && !BinaryExpressionVisitor
                .HasCommentTheWrappedFormCannotPlace(
                    binary))
        {
            return new DocConcat(
                [
                    HeaderAndArrow(
                        header),
                    BodyDoc(
                        binary,
                        static node =>
                            BinaryExpressionVisitor
                                .Build(
                                    (BinaryExpressionSyntax)node)),
                ]);
        }

        return new DocConcat(
            [
                HeaderAndArrow(
                    header),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            DocLine.Hard,
                            BodyDoc(
                                expression,
                                static node =>
                                    ExpressionVisitor
                                        .Build(
                                            (ExpressionSyntax)node)),
                        ])),
            ]);
    }

    private static DocConcat HeaderAndArrow(
        Doc header)
        => new(
            [
                header,
                new DocText(
                    " =>"),
            ]);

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

    private static NotImplementedException UnsupportedBody(
        LambdaExpressionSyntax lambda)
        => new(
            $"lambda body kind {lambda.Body.GetType().Name} is not supported");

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
                header.Text);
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
                                header.LaidOutList),
                    ]),
                WhenFlat: new DocText(
                    header.Text)),
            ShouldBreak: header.ListBreaks);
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
    /// True when <paramref name="lambda"/> renders fully on a single line — its body does
    /// not wrap under the unified rule (<see cref="ExpressionWrapping.Wraps"/>) and is not
    /// a block. An argument list whose only argument is such a
    /// lambda stays inline rather than chopping.
    /// </summary>
    public static bool IsInlineLambda(
        LambdaExpressionSyntax lambda)
        => !ExpressionWrapping
            .Wraps(
                lambda);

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
