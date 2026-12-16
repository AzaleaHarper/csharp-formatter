using Csf.Domain;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds the Doc IR for a file's using directives: each using's normalized text on
/// its own line, in tree order — <see cref="Rewriters.AlphabetizeUsingsRewriter"/> has
/// already sorted them within their blocks (global / regular / static / alias) — with a
/// blank line at a group boundary when <c>dotnet_separate_import_directive_groups</c>
/// asks for one. Comments above a directive are emitted; other trivia attached to it
/// (inline comments, <c>#pragma</c> annotations) is dropped by
/// <see cref="Microsoft.CodeAnalysis.SyntaxNodeExtensions.NormalizeWhitespace"/>.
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
            // here so file-level commentary doesn't get dropped.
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
                    DocLine.Hard);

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
