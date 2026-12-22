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
/// stays on the line. The body's continuation lines are indented from the line the lambda
/// starts on, never from the aligned parameters.
/// </summary>
internal static class LambdaVisitor
{
    public static Doc Build(
        LambdaExpressionSyntax lambda)
    {
        var header
            = Header(
                lambda);

        var (headerDoc,
             listHugs)
            = HeaderDoc(
                header);

        return lambda.Body switch
        {
            BlockSyntax block => BuildBlockBodied(
                block,
                headerDoc),
            ExpressionSyntax expression => BuildExpressionBodied(
                expression,
                header,
                headerDoc,
                lambda,
                listHugs),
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

    /// <summary>
    /// The header, everything before <c>=&gt;</c>: its text, or what precedes the list and
    /// then the list hugged to its parentheses (<see cref="ParameterListVisitor.BuildHugged"/>),
    /// or, with a comment at either end of it, chopped as a method's is
    /// (<see cref="ParameterListVisitor.Build"/>); either keeps each comment where it was and a
    /// list with a directive exactly as written. <c>ListHugs</c> tells which.
    /// </summary>
    private static (Doc Doc, bool ListHugs) HeaderDoc(
        LambdaHeader header)
    {
        if (header.LaidOutList is not { } list)
        {
            return (new DocText(
                        header.Text),
                    false);
        }

        var hugged
            = ParameterListVisitor.BuildHugged(
                list);

        return (new DocConcat(
                    [
                        new DocText(
                            header.Text[
                                ..^header
                                    .LaidOutListText
                                    .Length]),
                        hugged
                            ?? ParameterListVisitor.Build(
                                list),
                    ]),
                hugged is not null);
    }

    private static DocConcat BuildBlockBodied(
        BlockSyntax block,
        Doc header)
        => new DocConcat(
            [
                header,
                new DocText(
                    " =>"),
                BlockVisitor.Build(
                    block),
            ]);

    /// <summary>
    /// <c>=&gt;</c> and the body after the header, its continuation lines one level in from
    /// the lambda's own line (spec § 10). A list hugged to its parentheses leaves the lambda's
    /// last parameter line starting past the lambda; the body is then indented from the
    /// lambda's first column, not from that line nor, where the lambda starts after other
    /// code (<c>= (x,</c>), from the line's start, so the body stands apart from the lined-up
    /// parameters.
    /// </summary>
    private static Doc BuildExpressionBodied(
        ExpressionSyntax expression,
        LambdaHeader header,
        Doc headerDoc,
        LambdaExpressionSyntax lambda,
        bool listHugs)
    {
        // A comment or directive in the parameter list is placed by the list's own layout
        // (HeaderDoc) and one inside the body by the body's; a comment anywhere else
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

        DocConcat lambdaDoc
            = new(
                [
                    headerDoc,
                    new DocText(
                        " => "),
                    ExpressionVisitor.BuildReturnValue(
                        expression),
                ]);

        return listHugs
            ? new DocAlign(
                lambdaDoc)
            : lambdaDoc;
    }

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
