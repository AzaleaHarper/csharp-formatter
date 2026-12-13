using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a property accessor list. Spec § 4.6 (auto-property
/// <c>{ get; set; }</c> stays inline; accessor expression body wraps before
/// <c>=&gt;</c>) and § 4.10 (accessor block uses Allman). Distinguishes the
/// auto-property case (no accessor has a body) from the multi-line case
/// (at least one accessor has an expression or block body).
/// </summary>
/// <remarks>
/// Accessor-level attributes render on their own line ABOVE the accessor keyword
/// (Plan 4 Task 24e rule 5) — their presence forces the multi-line accessor-list
/// shape. Block-bodied accessors (with or without statements) delegate to
/// <see cref="BlockVisitor"/> for the body shape — including the spec § 4.8 blank-line-
/// around-control-transfer rule when the body contains return/throw/etc. The visitor
/// does NOT emit a leading or trailing newline; <see cref="PropertyVisitor"/> arranges
/// separation.
/// </remarks>
internal static class AccessorListVisitor
{
    public static Doc Build(
        AccessorListSyntax accessorList)
    {
        if (IsInlineableAutoPropertyList(accessorList))
        {
            return BuildAutoInline(
                accessorList);
        }

        return BuildMultiLine(
            accessorList);
    }

    private static DocText BuildAutoInline(
        AccessorListSyntax accessorList)
    {
        // Auto-property: each accessor is (modifiers +) keyword + semicolon. Render
        // inline as ` { get; private set; }` beside the header.
        var fragments
            = accessorList
                .Accessors
                .Select(a => $"{AccessorPrefix(a)};")
                .ToList();

        return new DocText(
            $" {{ {string
                .Join(
                    " ",
                    fragments)} }}");
    }

    private static string AccessorPrefix(
        AccessorDeclarationSyntax accessor)
    {
        // Modifiers (e.g. `private`) preserved in author order; Plan 3 / Task 20 normalizes.
        var modifiers
            = accessor.Modifiers.Count == 0
                ? ""
                : string
                    .Join(
                        " ",
                        accessor
                            .Modifiers
                            .Select(m => m.ValueText))
                    + """ """;

        return $"{modifiers}{accessor
            .Keyword
            .ValueText}";
    }

    private static DocConcat BuildMultiLine(
        AccessorListSyntax accessorList)
        // Allman braces around the accessor list, each accessor indented +1 from the
        // property header's indent. Comments and directives between the braces keep
        // their places as in a block: a comment after `{` on its line, the lines above
        // an accessor, a comment after an accessor on its line, the lines above `}`.
        => new DocConcat(
            [
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                CommentVisitor
                    .BuildTrailing(
                        accessorList.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildAccessorList(
                        accessorList)),
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "}"),
            ]);

    private static DocConcat BuildAccessorList(
        AccessorListSyntax accessorList)
    {
        List<Doc> docList
            = new(
                accessorList.Accessors.Count * 5 + 2);

        foreach (var accessor in accessorList
                .Accessors)
        {
            docList
                .Add(
                    new DocLine(
                        LineMode.Hard));

            // The comment and directive lines above the accessor (above its attributes,
            // when it has any: AttributeVisitor leaves the first list's to the caller).
            docList
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            accessor));

            // Plan 4 Task 24e rule 5: an accessor-level attribute renders on the
            // line ABOVE the keyword. AttributeVisitor.Build emits each attribute
            // followed by a hard line, so the keyword lands on the next line.
            docList
                .Add(
                    AttributeVisitor
                        .Build(
                            accessor.AttributeLists));

            docList
                .Add(
                    BuildAccessor(
                        accessor));

            docList
                .Add(
                    CommentVisitor
                        .BuildTrailing(
                            accessor));
        }

        // Comment and directive lines after the last accessor, with the `}` on the line
        // after the last one (as a block's).
        docList
            .Add(
                CommentVisitor
                    .BuildLeadingAsPreceding(
                        accessorList.CloseBraceToken));

        return new DocConcat(
            docList);
    }

    private static DocConcat BuildAccessor(
        AccessorDeclarationSyntax accessor)
    {
        var prefix
            = AccessorPrefix(
                accessor);

        if (HasExpressionBody(accessor))
        {
            return BuildExpressionBodiedAccessor(
                accessor,
                prefix);
        }

        if (IsAutoAccessor(accessor))
        {
            return BuildAutoAccessor(
                prefix);
        }

        return BuildBlockBodiedAccessor(
            accessor,
            prefix);
    }

    private static bool HasExpressionBody(
        AccessorDeclarationSyntax accessor)
        => accessor.ExpressionBody is not null;

    private static DocConcat BuildExpressionBodiedAccessor(
        AccessorDeclarationSyntax accessor,
        string prefix)
    {
        return new DocConcat(
            [
                new DocText(
                    prefix),
                ExpressionBodyDoc
                    .IndentedArrowLine(
                        accessor
                            .ExpressionBody!),
            ]);
    }

    private static bool IsAutoAccessor(
        AccessorDeclarationSyntax accessor)
        => accessor
            .Body is null
            && accessor
                .ExpressionBody is null;

    private static DocConcat BuildAutoAccessor(
        string prefix)
        // `prefix;` on its own line. Reachable only in the multi-line branch when one
        // accessor has a body and another is bare (e.g. `{ get => 0; set; }`).
        => new DocConcat(
            [
                new DocText(
                    $"{prefix};")
            ]);

    private static DocConcat BuildBlockBodiedAccessor(
        AccessorDeclarationSyntax accessor,
        string prefix)
        // `prefix\n{\n[stmts]\n}` — Allman block body via BlockVisitor. Empty body
        // collapses to `\n{\n}`; populated bodies render their statements at +1
        // relative to the accessor's brace level. Indent comes from the enclosing
        // DocIndent in BuildMultiLine.
        => new DocConcat(
            [
                new DocText(
                    prefix),
                BlockVisitor
                    .Build(
                        accessor
                            .Body!),
            ]);

    internal static bool IsInlineableAutoPropertyList(
        AccessorListSyntax accessorList)
        // An auto-property `{ get; set; }` stays inline ONLY when no accessor carries
        // an attribute — an accessor attribute renders on its own line above the
        // keyword (rule 5), which the inline form cannot express — and no comment or
        // directive sits between the braces, which the inline form would drop.
        => accessorList
            .Accessors
            .All(
                IsAutoAccessor)
            && accessorList
                .Accessors
                .All(
                    a =>
                        a.AttributeLists.Count == 0)
            && !HasCommentOrDirectiveInside(
                accessorList);

    // A comment or directive between the braces: after `{`, anywhere in an accessor, or
    // before `}`. The braces' outer trivia is the property's.
    private static bool HasCommentOrDirectiveInside(
        AccessorListSyntax accessorList)
        => accessorList
            .OpenBraceToken
            .TrailingTrivia
            .Any(
                IsCommentOrDirective)
            || accessorList
                .Accessors
                .Any(
                    accessor =>
                        accessor
                            .DescendantTrivia()
                            .Any(
                                IsCommentOrDirective))
            || accessorList
                .CloseBraceToken
                .LeadingTrivia
                .Any(
                    IsCommentOrDirective);

    private static bool IsCommentOrDirective(
        SyntaxTrivia trivia)
        => CommentVisitor
            .IsComment(
                trivia)
            || trivia
                .IsDirective
            || trivia
                .IsKind(
                    SyntaxKind.DisabledTextTrivia);
}
