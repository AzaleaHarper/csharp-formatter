using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a lambda expression: <c>x =&gt; body</c>,
/// <c>(x, y) =&gt; body</c>, <c>(int x) =&gt; body</c>, plus the block-bodied
/// forms. Spec § 4.10 — the <c>=&gt;</c> token always sits at the END of the
/// parameter line; the body wraps to the next line and indents +1 (or, for
/// block-bodied lambdas, opens an Allman brace pair on the next line). A parameter
/// list too long for its line chops as a method's does, one parameter per line one
/// level in, <c>) =&gt;</c> ending the last (her ruling 2026-12-13); the body keeps
/// its place, at the parameters' indent, as a method's <c>=&gt;</c> line is.
/// </summary>
/// <remarks>
/// Plan 2 / Task 17. The parameter portion (single bare-name parameter or a
/// parenthesized list with optional types and modifiers) renders via
/// <see cref="SyntaxNodeExtensions.NormalizeWhitespace"/> — its layout is
/// covered by the parameter list once Task 20 lands generic-aware types; for
/// now NormalizeWhitespace gives the canonical inline form. The body recurses
/// via <see cref="ExpressionVisitor"/> (expression body) or
/// <see cref="BlockVisitor"/> (block body).
/// </remarks>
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

        // A lambda renders fully inline unless its body wraps as a lambda body —
        // `x => x + 1`, `x => x.Value`, `item => item.ToString()`, `x => y => x + y` all
        // stay inline. Only a 2+-link chain body, a 2+-operator binary body, a conditional /
        // switch-expression body, or a block body makes the lambda wrap.
        if (ExpressionWrapping.WrapsAsLambdaBody(expression))
        {
            return BuildExpressionBodied(
                expression,
                headerDoc);
        }

        // An inline lambda stays on one line when the line fits in the width; when it
        // does not, its body goes on the next line one level in, the shape a lambda whose
        // body wraps takes (spec 4.2, 4.10). A comment or directive in its parameter list
        // alone is placed by the list's own layout (HeaderDoc), as a method's is: a list
        // that cannot be one line (a line comment, a directive) puts the body below. Any
        // other comment or directive inside keeps the inline form, which the wrapped form
        // would not place, and so does an inline form that already spans lines (a verbatim
        // string's own line break): the fit test cannot pass over it, so a group would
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
        // The whole lambda on a single line. NormalizeWhitespace gives the canonical
        // inline form (`x => x + 1`), suppressing rule 1's binary wrapping per rule 3.
        // SafeNormalizedText keeps a verbatim escaped-quote interpolated body intact
        // (issue #241).
        => new DocText(
            NormalizedText
                .SafeNormalizedText(
                    lambda)
                .Trim());

    /// <summary>
    /// Builds the wrapped form — <c>header =&gt;</c> then the body on the next line at
    /// +1 — regardless of the inline rule. Issue #297: an inline-eligible lambda in
    /// argument position still needs a multi-line fallback for when the flat form
    /// overflows the width budget; the caller puts this behind a
    /// <see cref="DocIfBreak"/> so it renders only when the enclosing group breaks.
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
        // `header =>` then BlockVisitor.Build emits `\n{\n…\n}`. The block's Allman
        // brace pair aligns under the `header =>` line — one indent level (+4) past
        // the lambda's start column — with the block body a further +4 inside. So a
        // lambda nested in a chopped argument list opens its `{` under its own `=>`,
        // never hanging to the left of it.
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
        // A 2+-operator binary body — the very chain whose wrapping made the lambda
        // take this path (WrapsAsLambdaBody) — must not then render flat below the
        // `=>` (#297). BinaryExpressionVisitor.Build chops per operand and brings its
        // own +1 indent AND leading hard line, so it glues directly onto the header:
        // `x =>` ⏎ `    a` ⏎ `    && b`. Adding this method's usual hard line as well
        // would render a stray blank line between `=>` and the first operand.
        //
        // A comment before one of the chain's operators stays on its own line above that
        // operator's line (BinaryExpressionVisitor.Build). A leading comment anywhere
        // else in the chain is not placed by the wrapped form, so such a chain keeps the
        // flat body path below: Roslyn's NormalizeWhitespace preserves it, though it
        // may move it onto the line before (#296).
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

        // `header =>\n    body` — hard line after `=>`, body indented +1 from
        // the lambda's start column. Spec § 4.10.
        return new DocConcat(
            [
                HeaderAndArrow(
                    header),
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            BodyDoc(
                                expression,
                                static node =>
                                    ExpressionVisitor
                                        .Build(
                                            (ExpressionSyntax)node)),
                        ])),
            ]);
    }

    // The header, then ` =>`.
    private static DocConcat HeaderAndArrow(
        Doc header)
        => new(
            [
                header,
                new DocText(
                    " =>"),
            ]);

    // The body's layout, built once per document build and shared by the lambda's inline and
    // wrapped forms (LambdaBodyDocs): a lambda in argument position is assembled in each form,
    // and a body holding such a lambda would otherwise be laid out twice per level of nesting.
    // Inside a flat interpolation hole the layout depends on that scope, so it is built in place.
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
    /// The header, everything before <c>=&gt;</c>: the text it always was while its line fits;
    /// a parenthesized lambda's parameter list too long for that line chops as a method's does
    /// (<see cref="ParameterListVisitor"/>), what comes before it (attributes, modifiers, a
    /// return type) kept on the first line. A list with comments chops as a method's does,
    /// each comment kept where it was; one with a line comment never stays on one line. A
    /// list with a directive in it is kept exactly as written, as a method's is, and one in an
    /// interpolation hole stays the text.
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
    /// The header once: its text, and the parameter list it lays out with
    /// <see cref="ParameterListVisitor"/> — a parenthesized lambda's list of one or more
    /// parameters whose text ends the header's — with that list's text. No list for any other
    /// lambda, nor in an interpolation hole: the header then stays its text.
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
        // Normalize the whole lambda, then cut at its own arrow token. Not at the first `=>` in
        // the text: a default value or an attribute's string before the arrow may hold one
        // (`(string separator = " => ") => ...`), and the cut there broke the lambda. One cut
        // serves every lambda kind (simple / parenthesized) and every optional component
        // (attributes / modifiers / return type / param list).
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
        => parameterList
            .WithoutTrivia()
            .NormalizeSpacing()
            .ToFullString()
            .Trim();

    /// <summary>
    /// True when <paramref name="lambda"/> renders fully on a single line — its body does
    /// not wrap under the unified rule (<see cref="ExpressionWrapping.Wraps"/>) and is not
    /// a block. Plan 4 Task 24f gap 6: an argument list whose only argument is such a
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
