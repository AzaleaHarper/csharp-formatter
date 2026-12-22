using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a property accessor list: an auto-property stays inline as
/// <c>{ get; set; }</c>, any accessor with a body puts the list in Allman braces with
/// the expression body's <c>=&gt;</c> starting its own line (spec § 6, § 5).
/// </summary>
/// <remarks>
/// Emits no leading or trailing newline; <see cref="PropertyVisitor"/> arranges the
/// separation.
/// </remarks>
internal static class AccessorListVisitor
{
    public static Doc Build(
        AccessorListSyntax accessorList)
    {
        if (IsInlineableAutoPropertyList(accessorList))
        {
            return BuildAutoInline(accessorList);
        }

        return BuildMultiLine(accessorList);
    }

    private static DocText BuildAutoInline(
        AccessorListSyntax accessorList)
    {
        var fragments
            = accessorList
                .Accessors
                .Select(a => $"{AccessorPrefix(a)};")
                .ToList();

        return new DocText(
            $" {{ {string.Join(
                " ",
                fragments)} }}");
    }

    private static DocConcat BuildMultiLine(
        AccessorListSyntax accessorList)
        => new DocConcat(
            [
                DocLine.Hard,
                new DocText("{"),
                CommentVisitor.BuildTrailing(accessorList.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildAccessorList(accessorList)),
                DocLine.Hard,
                new DocText("}"),
            ]);

    private static DocConcat BuildAccessorList(
        AccessorListSyntax accessorList)
    {
        List<Doc> docList
            = new(
                accessorList
                    .Accessors
                    .Count
                    * 5
                    + 2);

        foreach (var accessor in accessorList.Accessors)
        {
            docList.Add(DocLine.Hard);

            // AttributeVisitor leaves the first attribute list's leading trivia to its caller.
            docList.Add(
                CommentVisitor.BuildLeading(accessor));

            docList.Add(
                AttributeVisitor.Build(accessor.AttributeLists));

            docList.Add(
                BuildAccessor(accessor));

            docList.Add(
                CommentVisitor.BuildTrailing(accessor));
        }

        docList.Add(
            CommentVisitor.BuildLeadingAsPreceding(
                accessorList.CloseBraceToken));

        return new DocConcat(docList);
    }

    private static Doc BuildAccessor(
        AccessorDeclarationSyntax accessor)
    {
        var prefix
            = AccessorPrefix(accessor);

        if (HasExpressionBody(accessor))
        {
            return BuildExpressionBodiedAccessor(
                accessor,
                prefix);
        }

        if (IsAutoAccessor(accessor))
        {
            return BuildAutoAccessor(prefix);
        }

        return BuildBlockBodiedAccessor(
            accessor,
            prefix);
    }

    private static string AccessorPrefix(
        AccessorDeclarationSyntax accessor)
    {
        var modifiers
            = accessor
                .Modifiers
                .Count
            == 0
            ? ""
            : string.Join(
                " ",
                accessor
                    .Modifiers
                    .Select(m => m.ValueText))
                + """ """;

        return $"{modifiers}{accessor
            .Keyword
            .ValueText}";
    }

    private static bool HasExpressionBody(
        AccessorDeclarationSyntax accessor)
        => accessor.ExpressionBody is not null;

    private static Doc BuildExpressionBodiedAccessor(
        AccessorDeclarationSyntax accessor,
        string prefix)
    {
        DocConcat arrowLine
            = new(
                [
                    new DocText(prefix),
                    ExpressionBodyDoc.IndentedArrowLine(
                        accessor.ExpressionBody!),
                ]);

        // An accessor whose body is an atom or a pair (`get => _name;`,
        // `set => _name = value;`) stays on one line while it fits in 80 columns, as an
        // auto-accessor does; past it `=>` takes its own line (spec § 3, exception 11).
        return HasOneLineBody(accessor)
            ? new DocGroup(
                new DocIfBreak(
                    WhenBroken: arrowLine,
                    WhenFlat: new DocConcat(
                        [
                            new DocText($"{prefix} => "),
                            ExpressionVisitor.Build(
                                accessor
                                    .ExpressionBody!
                                    .Expression),
                            new DocText(";"),
                        ])))
            : arrowLine;
    }

    // An atom, a pair, or an assignment of an atom to an atom, with no comment or directive
    // from the keyword to the `;` and no token spanning lines.
    private static bool HasOneLineBody(
        AccessorDeclarationSyntax accessor)
        => accessor.ExpressionBody is
        {
            Expression: var body,
        }
        && (Pairs.IsWrittenWhole(body)
            || body is AssignmentExpressionSyntax assignment
                && Atoms.IsAtom(assignment.Left)
                && Atoms.IsAtom(assignment.Right))
        && !NormalizedText.HasMultiLineToken(body)
        && !accessor
            .Keyword
            .TrailingTrivia
            .Any(IsCommentOrDirective)
        && !accessor
            .ExpressionBody
            .DescendantTrivia()
            .Any(IsCommentOrDirective)
        && !accessor
            .SemicolonToken
            .LeadingTrivia
            .Any(IsCommentOrDirective);

    private static DocConcat BuildAutoAccessor(
        string prefix)
        => new DocConcat(
            [
                new DocText($"{prefix};"),
            ]);

    private static DocConcat BuildBlockBodiedAccessor(
        AccessorDeclarationSyntax accessor,
        string prefix)
        => new DocConcat(
            [
                new DocText(prefix),
                BlockVisitor.Build(accessor.Body!),
            ]);

    internal static bool IsInlineableAutoPropertyList(
        AccessorListSyntax accessorList)
        // The inline form has no place for an accessor attribute (spec § 6 puts it on its
        // own line) nor for a comment or directive between the braces.
        => accessorList
            .Accessors
            .All(IsAutoAccessor)
        && accessorList
            .Accessors
            .All(
                a => a
                    .AttributeLists
                    .Count
                    == 0)
        && !HasCommentOrDirectiveInside(accessorList);

    private static bool IsAutoAccessor(
        AccessorDeclarationSyntax accessor)
        => accessor.Body is null && accessor.ExpressionBody is null;

    // The braces' outer trivia belongs to the property, so only the inside is inspected.
    private static bool HasCommentOrDirectiveInside(
        AccessorListSyntax accessorList)
        => accessorList
            .OpenBraceToken
            .TrailingTrivia
            .Any(IsCommentOrDirective)
        || accessorList
            .Accessors
            .Any(
                accessor => accessor
                    .DescendantTrivia()
                    .Any(IsCommentOrDirective))
        || accessorList
            .CloseBraceToken
            .LeadingTrivia
            .Any(IsCommentOrDirective);

    private static bool IsCommentOrDirective(
        SyntaxTrivia trivia)
        => CommentTrivia.IsAny(trivia)
        || trivia.IsDirective
        || trivia.IsKind(SyntaxKind.DisabledTextTrivia);
}
