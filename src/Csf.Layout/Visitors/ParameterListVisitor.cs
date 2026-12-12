using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a method/ctor/op/indexer parameter list. Spec § 4.3 (chop_always):
/// any non-empty list ALWAYS chops with one parameter per line; empty <c>()</c> stays
/// inline. The closing token sits at the end of the last parameter's line, never on
/// its own line — unless a comment ends that line. C# disallows trailing commas in
/// parameter lists, so the spec's trailing-comma rule (§ line 146) does not apply here.
/// <para>
/// Comments stay where they were, exactly as in an argument list (the chopper is
/// <see cref="ArgumentListVisitor.BuildChopped"/>): after the open bracket, on their own
/// lines above a parameter, after a parameter's comma, after the last parameter, on their
/// own lines before the closing bracket, and an inline <c>/* label */</c> before a
/// parameter. A blank line before a comment is not kept, as in an argument list.
/// </para>
/// </summary>
/// <remarks>
/// Handles both <see cref="ParameterListSyntax"/> (round brackets — methods, ctors,
/// operators, conversion operators) and <see cref="BracketedParameterListSyntax"/>
/// (square brackets — indexers). The bracket pair is selected from the syntax kind;
/// the chop rule is identical for both.
/// </remarks>
internal static class ParameterListVisitor
{
    /// <summary>
    /// The list, then a same-line comment after its closing bracket
    /// (<c>void M() // note</c>). A line comment there makes the caller put an empty
    /// body on the next line (<see cref="CommentVisitor.EndsWithLineComment"/>). Before
    /// an expression body's <c>=&gt;</c> the comment is left to
    /// <see cref="ExpressionBodyDoc"/>, which puts it on its own line above the arrow.
    /// </summary>
    public static Doc Build(
        BaseParameterListSyntax parameterList)
    {
        var closeToken
            = BracketTokens(
                parameterList)
                .Close;

        return new DocConcat(
            [
                BuildList(
                    parameterList),
                closeToken
                    .GetNextToken()
                    .IsKind(
                        SyntaxKind.EqualsGreaterThanToken)
                    ? DocEmpty.Instance
                    : CommentVisitor
                        .BuildTrailing(
                            closeToken),
            ]);
    }

    private static (SyntaxToken Open, SyntaxToken Close) BracketTokens(
        BaseParameterListSyntax parameterList)
        => parameterList switch
        {
            BracketedParameterListSyntax bracketed => (
                Open: bracketed
                    .OpenBracketToken,
                Close: bracketed
                    .CloseBracketToken),
            ParameterListSyntax parenthesized => (
                Open: parenthesized
                    .OpenParenToken,
                Close: parenthesized
                    .CloseParenToken),
            _ =>
                throw new NotImplementedException(
                    $"parameter list kind {parameterList.GetType().Name} is not supported"),
        };

    private static Doc BuildList(
        BaseParameterListSyntax parameterList)
    {
        var brackets
            = BracketsFor(
                parameterList);

        // A parameter list with interleaved preprocessor directives — a parameter parked
        // inside an `#if`/`#endif` (issue #238) — cannot be safely re-chopped: the
        // per-parameter renderer drops the directive trivia and the disabled-text parameter
        // it brackets, changing the token stream. Preserve the whole list verbatim so every
        // directive and parameter survives, mirroring the "contains directives -> leave
        // alone" guards in the rewriters.
        if (parameterList.ContainsDirectives)
        {
            return VerbatimDoc(
                parameterList);
        }

        if (parameterList.Parameters.Count == 0)
        {
            return new DocText(
                $"{brackets
                    .Open}{brackets
                    .Close}");
        }

        var (
            openToken,
            closeToken)
            = BracketTokens(
                parameterList);

        return ArgumentListVisitor
            .BuildChopped(
                argumentDocs: ArgumentListVisitor
                    .RenderArguments(
                        parameterList.Parameters,
                        openToken,
                        RenderParameter),
                brackets: brackets,
                closeLeading: ArgumentListVisitor
                    .CloseLeading(
                        closeToken),
                linePrefix: "",
                openParenTrailing: ArgumentListVisitor
                    .OpenParenTrailing(
                        openToken),
                separatorComments: ArgumentListVisitor
                    .SeparatorComments(
                        parameterList.Parameters));
    }

    private static (string Open, string Close) BracketsFor(
        BaseParameterListSyntax parameterList)
        => parameterList switch
        {
            BracketedParameterListSyntax => (
                Open: "[",
                Close: "]"),
            ParameterListSyntax => (
                Open: "(",
                Close: ")"),
            _ =>
                throw new NotImplementedException(
                    $"parameter list kind {parameterList.GetType().Name} is not supported"),
        };

    /// <summary>
    /// Reproduces the parameter list's source text byte-for-byte: the opening bracket on
    /// the current line, then every subsequent source line at column zero so a directive
    /// (<c>#if</c> / <c>#endif</c>) lands flush-left per spec § 4.14 and a disabled-text
    /// parameter keeps its baked-in indent. Used only when the list carries interleaved
    /// directives; the structured chopper handles every other list.
    /// </summary>
    private static DocConcat VerbatimDoc(
        BaseParameterListSyntax parameterList)
    {
        var lines
            = parameterList
                .WithoutTrivia()
                .ToFullString()
                .Split(
                    '\n');

        List<Doc> docList
            = new(
                lines.Length * 2)
            {
                new DocText(
                    lines[0]
                        .TrimEnd(
                            '\r')),
            };

        for (
            var index = 1;
            index < lines.Length;
            index++)
        {
            docList
                .Add(
                    DocColumnZeroLine.Instance);

            docList
                .Add(
                    new DocText(
                        lines[index]
                            .TrimEnd(
                                '\r')));
        }

        return new DocConcat(
            docList);
    }

    /// <summary>
    /// One parameter: its own-line comments above it and an inline <c>/* label */</c>
    /// before it (<see cref="CommentVisitor.BuildArgumentLeading"/>), then its canonical
    /// text. NormalizeWhitespace gives canonical spacing inside attributes, modifiers,
    /// type, identifier, and default-value clause; a constant verbatim escaped-quote
    /// interpolated default value is kept intact (issue #241), and a line comment inside
    /// the parameter (<c>[Attr] // note</c>) keeps the next line at the parameter's indent
    /// (<see cref="NormalizedText.SafeNormalizedDoc"/>).
    /// </summary>
    private static DocConcat RenderParameter(
        ParameterSyntax parameter)
        => new(
            [
                CommentVisitor
                    .BuildArgumentLeading(
                        parameter),
                NormalizedText
                    .SafeNormalizedDoc(
                        parameter),
            ]);
}
