using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a round or bracketed parameter list: a non-empty list always chops one
/// parameter per line with the closing bracket on the last line (spec § 3), and comments
/// keep their places as in an argument list (<see cref="ArgumentListVisitor.BuildChopped"/>).
/// </summary>
internal static class ParameterListVisitor
{
    /// <summary>
    /// The list, then a same-line comment after its closing bracket. Before an expression
    /// body's <c>=&gt;</c> that comment is left to <see cref="ExpressionBodyDoc"/>, which puts
    /// it on its own line above the arrow.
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
                    : CommentVisitor.BuildTrailing(
                        closeToken),
            ]);
    }

    private static Doc BuildList(
        BaseParameterListSyntax parameterList)
    {
        var brackets
            = BracketsFor(
                parameterList);

        // A list with a directive among its parameters is kept verbatim: the per-parameter
        // renderer would drop the directive trivia and the disabled-text parameter it brackets.
        if (parameterList.ContainsDirectives)
        {
            return VerbatimDoc(
                parameterList);
        }

        if (parameterList
            .Parameters
            .Count
            == 0)
        {
            return new DocText(
                $"{brackets.Open}{brackets.Close}");
        }

        var (openToken,
             closeToken)
            = BracketTokens(
                parameterList);

        return ArgumentListVisitor.BuildChopped(
            argumentDocs: ArgumentListVisitor.RenderArguments(
                parameterList.Parameters,
                openToken,
                RenderParameter),
            brackets: brackets,
            closeLeading: ArgumentListVisitor.CloseLeading(
                closeToken),
            linePrefix: "",
            openParenTrailing: ArgumentListVisitor.OpenParenTrailing(
                openToken),
            separatorComments: ArgumentListVisitor.SeparatorComments(
                parameterList.Parameters));
    }

    private static (string Open, string Close) BracketsFor(
        BaseParameterListSyntax parameterList)
        => parameterList switch
        {
            BracketedParameterListSyntax => (Open: "[",
                                             Close: "]"),
            ParameterListSyntax => (Open: "(",
                                    Close: ")"),
            _ => throw new NotImplementedException(
                $"parameter list kind {parameterList.GetType().Name} is not supported"),
        };

    private static (SyntaxToken Open, SyntaxToken Close) BracketTokens(
        BaseParameterListSyntax parameterList)
        => parameterList switch
        {
            BracketedParameterListSyntax bracketed => (
                Open: bracketed.OpenBracketToken,
                Close: bracketed.CloseBracketToken),
            ParameterListSyntax parenthesized => (
                Open: parenthesized.OpenParenToken,
                Close: parenthesized.CloseParenToken),
            _ => throw new NotImplementedException(
                $"parameter list kind {parameterList.GetType().Name} is not supported"),
        };

    /// <summary>
    /// A lambda's list of two or more parameters, then <paramref name="afterClose"/> (the
    /// arrow and the body) in the list's frame: hugged to its parentheses, the first parameter
    /// beside <c>(</c> and each later one lined up with it, or chopped as a method's list where
    /// a comment at either end or the width calls for it
    /// (<see cref="ArgumentListVisitor.BuildHuggedOrChopped"/>, spec § 10). A list with a
    /// directive among its parameters stays as written, the rest after it.
    /// </summary>
    public static Doc BuildLambdaList(
        ParameterListSyntax parameterList,
        Doc afterClose)
    {
        if (parameterList.ContainsDirectives)
        {
            return new DocConcat(
                [
                    VerbatimDoc(
                        parameterList),
                    afterClose,
                ]);
        }

        var parameters
            = parameterList.Parameters;

        return ArgumentListVisitor.BuildHuggedOrChopped(
            argumentDocs: ArgumentListVisitor.RenderArguments(
                parameters,
                parameterList.OpenParenToken,
                RenderParameter),
            brackets: ArgumentListVisitor.RoundBrackets,
            closeLeading: ArgumentListVisitor.CloseLeading(
                parameterList.CloseParenToken),
            commentAtOpen: CommentVisitor.HasTrailingComment(
                parameterList.OpenParenToken)
                || CommentVisitor.HasLeadingCommentOrDirective(
                    parameters[0]),
            openParenTrailing: ArgumentListVisitor.OpenParenTrailing(
                parameterList.OpenParenToken),
            separatorComments: ArgumentListVisitor.SeparatorComments(
                parameters),
            afterClose: afterClose);
    }

    /// <summary>
    /// The list's source text, every line after the first at column zero so a directive lands
    /// at column 0 (spec § 14) and a disabled-text parameter keeps its indent.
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

    private static DocConcat RenderParameter(
        ParameterSyntax parameter)
        => new(
            [
                CommentVisitor.BuildArgumentLeading(
                    parameter),
                ParameterDoc(
                    parameter),
            ]);

    /// <summary>
    /// A parameter's text: the name stays beside the type, and the type breaks inside its
    /// <c>&lt;...&gt;</c> only when it is too long by itself (spec § 6). The head is rebuilt
    /// from its pieces only when they give back the normalized text exactly; anything else
    /// (no type, a comment inside, a verbatim default) stays as it was.
    /// </summary>
    private static Doc ParameterDoc(
        ParameterSyntax parameter)
    {
        var doc
            = NormalizedText.SafeNormalizedDoc(
                parameter);

        if (parameter.Type is null
            || doc is not DocText
            {
                Value: var text,
            })
        {
            return doc;
        }

        var tail
            = parameter.Default is null
            ? parameter
                .Identifier
                .IdentifierText()
            : $"{parameter
                .Identifier
                .IdentifierText()} {NormalizedText.FlatText(
                parameter.Default)}";

        var typeAndTail
            = $"{TypeReferenceVisitor.Render(
                parameter.Type)} {tail}";

        if (!text
            .EndsWith(
                typeAndTail,
                StringComparison.Ordinal)
            || text.Length > typeAndTail.Length
                && text[
                    text.Length
                        - typeAndTail.Length
                        - 1]
                    != ' ')
        {
            return doc;
        }

        var prefix
            = text[..^typeAndTail.Length];

        if (parameter.Default is not { } equalsValueClause)
        {
            return WithAttributesAbove(
                head: modifiers => DeclarationHeadDoc.Build(
                    afterName: DocEmpty.Instance,
                    name: tail,
                    nameStays: true,
                    prefix: modifiers,
                    type: parameter.Type),
                parameter,
                prefix);
        }

        // An atom default stays beside the name as a header declaration's value does; any
        // other splits at `=` as a declaration does (spec § 3).
        return WithAttributesAbove(
            head: modifiers => DeclarationHeadDoc.Build(
                afterName: Atoms.IsAtom(
                    equalsValueClause.Value)
                    ? new DocText(
                        tail[
                            parameter
                                .Identifier
                                .IdentifierText()
                                .Length..])
                    : EqualsClauseDoc.BuildWrapped(
                        "=",
                        DocEmpty.Instance,
                        ExpressionVisitor.BuildOnContinuationLine(
                            equalsValueClause.Value)),
                name: parameter
                    .Identifier
                    .IdentifierText(),
                nameStays: true,
                prefix: modifiers,
                type: parameter.Type),
            parameter,
            prefix);
    }

    /// <summary>
    /// The head after its attribute lists: on one line while the parameter fits there,
    /// otherwise the lists on a line of their own above it at the parameter's indent
    /// (spec § 6), one per line when they are too long together. When
    /// <paramref name="prefix"/> is not exactly the lists and the modifiers (a comment between
    /// them, say), the head takes it all.
    /// </summary>
    private static Doc WithAttributesAbove(
        Func<string, Doc> head,
        ParameterSyntax parameter,
        string prefix)
    {
        var modifiers
            = DeclarationHeadDoc.ModifiersText(
                parameter.Modifiers);

        var listDocs
            = parameter
                .AttributeLists
                .Count
            > 0
            && prefix
                .EndsWith(
                    modifiers,
                    StringComparison.Ordinal)
            ? ListDocs(
                attributesText: prefix[..^modifiers.Length],
                lists: parameter.AttributeLists)
            : null;

        if (listDocs is null)
        {
            return head(
                prefix);
        }

        return new DocGroup(
            new DocConcat(
                [
                    new DocGroup(
                        new DocConcat(
                            listDocs)),
                    new DocLine(
                        LineMode.Soft),
                    head(
                        modifiers),
                ]));
    }

    // Null unless attributesText is exactly the lists glued as Roslyn writes them (`[A][B]`)
    // plus one space.
    private static List<Doc>? ListDocs(
        string attributesText,
        SyntaxList<AttributeListSyntax> lists)
    {
        List<Doc> docs
            = [];

        var position
            = 0;

        foreach (var list in lists)
        {
            if (docs.Count > 0)
            {
                docs
                    .Add(
                        new DocLine(
                            LineMode.SoftLine));
            }

            var listText
                = NormalizedText.SafeFlatText(
                    list);

            if (!attributesText
                .AsSpan(
                    position)
                .StartsWith(
                    listText,
                    StringComparison.Ordinal))
            {
                return null;
            }

            position
                += listText.Length;

            docs
                .Add(
                    new DocText(
                        listText));
        }

        return attributesText[position..] == " "
            ? docs
            : null;
    }
}
