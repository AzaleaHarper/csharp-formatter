using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a lambda (spec § 10): <c>=&gt;</c> and the start of the body stay on
/// the parameter line and the body lays out as a <c>return</c> value does (spec § 3,
/// exception 1); a block body opens <c>{</c> on the next line at the indent of the line the
/// lambda starts on; a parenthesized list of two or more parameters chops hugged to its
/// parentheses, the first parameter beside <c>(</c>, each later one lined up with it and
/// <c>) =&gt;</c> ending the last, where a single parameter, typed or not, is one part and
/// stays on the line. An expression body's continuation lines are one level in from the line
/// its <c>) =&gt;</c> ends.
/// </summary>
internal static class LambdaVisitor
{
    public static Doc Build(
        LambdaExpressionSyntax lambda)
    {
        var header
            = Header(
                lambda);

        return lambda.Body switch
        {
            BlockSyntax block => BuildBlockBodied(
                block,
                header),
            ExpressionSyntax expression => BuildExpressionBodied(
                expression,
                header,
                lambda),
            _ => throw UnsupportedBody(
                lambda),
        };
    }

    /// <summary>
    /// The header text and, for a parenthesized lambda with two or more parameters whose
    /// list text ends the header's and that is not in an interpolation hole, the list to
    /// lay out.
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
                    Parameters.Count: > 1,
                } parameterList,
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
            .ToFullString()[
                ..(normalized
                    .ArrowToken
                    .SpanStart
                    - normalized
                        .FullSpan
                        .Start)]
            .Trim();
    }

    private static string ListText(
        ParameterListSyntax parameterList)
        => NormalizedText.FlatText(
            parameterList);

    // The block opens `{` at the indent of the line the lambda starts on (spec § 10), so it
    // follows the list's frame rather than sitting in it.
    private static DocConcat BuildBlockBodied(
        BlockSyntax block,
        LambdaHeader header)
        => new DocConcat(
            [
                HeaderThen(
                    header,
                    DocEmpty.Instance),
                new DocText(
                    " =>"),
                BlockVisitor.Build(
                    block),
            ]);

    private static Doc BuildExpressionBodied(
        ExpressionSyntax expression,
        LambdaHeader header,
        LambdaExpressionSyntax lambda)
    {
        // A comment or directive in the parameter list is placed by the list's own layout
        // (HeaderThen) and one inside the body by the body's; a comment anywhere else
        // (`x /* note */ => body`, `=> // note`) has no place in the laid-out form, so the
        // lambda keeps its one-line text (spec § 3, exception 7). So does a lambda in an
        // interpolation hole kept on one line (exception 8).
        if (SemanticContext.InFlatInterpolationHole
            || !CommentVisitor.HasNothingButWhitespaceInside(
                lambda,
                header.LaidOutList is { } list
                    ? [
                        list,
                        expression,
                    ]
                    : [
                        expression,
                    ]))
        {
            return new DocText(
                NormalizedText.SafeFlatText(
                    lambda));
        }

        return HeaderThen(
            header,
            new DocConcat(
                [
                    new DocText(
                        " => "),
                    ExpressionVisitor.BuildReturnValue(
                        expression),
                ]));
    }

    /// <summary>
    /// The header, everything before <c>=&gt;</c>, then <paramref name="afterHeader"/>: the
    /// header's text, or what precedes the list and then the list
    /// (<see cref="ParameterListVisitor.BuildLambdaList"/>) with <paramref name="afterHeader"/>
    /// in its frame, so a body that breaks continues one level in from the line
    /// <c>) =&gt;</c> ends, as any construct continues one level in from the line it starts
    /// on (spec § 3, § 10).
    /// </summary>
    private static DocConcat HeaderThen(
        LambdaHeader header,
        Doc afterHeader)
        => header.LaidOutList is { } list
        ? new DocConcat(
            [
                new DocText(
                    header.Text[
                        ..^header
                            .LaidOutListText
                            .Length]),
                ParameterListVisitor.BuildLambdaList(
                    list,
                    afterHeader),
            ])
        : new DocConcat(
            [
                new DocText(
                    header.Text),
                afterHeader,
            ]);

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
        string Text);
}
