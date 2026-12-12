using Csf.Domain;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a file's using directives. Plan 1: emit each using's
/// normalized text on its own line, in author's order. Note: author trivia
/// (inline comments, #pragma annotations, etc. attached to using directives)
/// is dropped by <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>.
/// Plan 3 will introduce the 4-block sort (System / others / using-static / aliases).
/// </summary>
internal static class UsingsVisitor
{
    public static Doc Build(
        IReadOnlyList<UsingDirectiveSyntax> usings)
    {
        if (usings.Count == 0)
        {
            return DocEmpty.Instance;
        }

        var separateGroups
            = SemanticContext.SeparateImportDirectiveGroups;

        List<Doc> items
            = new(
                usings.Count * 4);

        string? previousGroupKey
            = null;

        foreach (var usingDirective in usings)
        {
            var groupKey
                = GroupKeyOf(
                    usingDirective);

            if (GroupBoundaryRequiresBlankLine(
                groupKey,
                previousGroupKey,
                separateGroups))
            {
                items
                    .Add(
                        LayoutConstants.BlankLine());
            }

            // Leading trivia (file-top comments, comments above a specific using) emit
            // here so file-level commentary doesn't get dropped. Plan 3's 4-block sort
            // rebuilds using text from scratch and will re-route trivia accordingly.
            items
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            usingDirective));

            // WithoutTrivia first: NormalizeWhitespace preserves the using directive's
            // leading comments verbatim, but CommentVisitor already emitted them — so the
            // raw call would render every file-top comment twice.
            items
                .Add(
                    new DocText(
                        usingDirective
                            .WithoutTrivia()
                            .NormalizeSpacing()
                            .ToFullString()
                            .TrimEnd()));

            // TrimEnd: NormalizeWhitespace appends trailing newline trivia we don't want.
            items
                .Add(
                    new DocLine(
                        LineMode.Hard));

            previousGroupKey
                = groupKey;
        }

        return new DocConcat(
            items);
    }

    // The group key: kind block + root namespace segment. `dotnet format` groups `using static` and
    // alias directives separately from regular usings even when the root segment matches, so the
    // kind is part of the key.
    private static string GroupKeyOf(
        UsingDirectiveSyntax usingDirective)
        => $"{AlphabetizeUsingsRewriter.BlockKindOf(usingDirective)}:{FirstSegmentOf(usingDirective)}";

    private static string FirstSegmentOf(
        UsingDirectiveSyntax usingDirective)
    {
        var nameSyntax
            = usingDirective
                .Name;

        while (nameSyntax is QualifiedNameSyntax qualifiedName)
        {
            nameSyntax
                = qualifiedName
                    .Left;
        }

        return (nameSyntax as IdentifierNameSyntax)
            ?.Identifier
            .ValueText
            ?? nameSyntax
                ?.ToString()
            ?? string.Empty;
    }

    // dotnet_separate_import_directive_groups puts a blank between groups, where a group is a run of
    // directives sharing both KIND (global/regular/static/alias) AND root namespace segment —
    // matching `dotnet format`, which separates on either change. No blank before the first group.
    private static bool GroupBoundaryRequiresBlankLine(
        string groupKey,
        string? previousGroupKey,
        bool separateGroups)
        => separateGroups
            && previousGroupKey is not null
            && groupKey != previousGroupKey;
}
