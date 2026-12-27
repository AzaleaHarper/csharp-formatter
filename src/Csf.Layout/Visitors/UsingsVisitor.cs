using Csf.Domain;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for the <c>extern alias</c> lines and using directives at the head of a file
/// or namespace, one per line in tree order
/// (<see cref="AlphabetizeUsingsRewriter"/> has already sorted them, spec § 6), with a blank
/// line at a group boundary when <c>dotnet_separate_import_directive_groups</c> asks for one.
/// </summary>
internal static class UsingsVisitor
{
    public static Doc Build(
        IReadOnlyList<ExternAliasDirectiveSyntax> externs,
        IReadOnlyList<UsingDirectiveSyntax> usings)
    {
        if (externs.Count + usings.Count
            == 0)
        {
            return DocEmpty.Instance;
        }

        var separateGroups
            = SemanticContext.SeparateImportDirectiveGroups;

        List<Doc> items
            = new(
                (externs.Count + usings.Count)
                    * 4);

        // The language wants them first; they stay in the order they are written in.
        foreach (var externAlias in externs)
        {
            AddDirective(
                externAlias,
                items);
        }

        string? previousGroupKey
            = null;

        foreach (var usingDirective in usings)
        {
            var groupKey
                = GroupKeyOf(usingDirective);

            if (GroupBoundaryRequiresBlankLine(
                groupKey,
                previousGroupKey,
                separateGroups))
            {
                items.Add(LayoutConstants.BlankLine());
            }

            AddDirective(
                usingDirective,
                items);

            previousGroupKey
                = groupKey;
        }

        return new DocConcat(items);
    }

    private static void AddDirective(
        SyntaxNode directive,
        List<Doc> items)
    {
        items.Add(
            CommentVisitor.BuildLeading(directive));

        // WithoutTrivia first: the leading comments were emitted above, and NormalizeSpacing
        // would keep them in the text, rendering every file-top comment twice. TrimEnd
        // drops the newline NormalizeSpacing appends.
        items.Add(
            new DocText(
                directive
                    .WithoutTrivia()
                    .NormalizeSpacing()
                    .ToFullString()
                    .TrimEnd()));

        // The comment at the end of the directive's line stays there (spec § 6).
        items.Add(
            CommentVisitor.BuildTrailing(directive));

        items.Add(DocLine.Hard);
    }

    // The kind is part of the key: `dotnet format` groups `using static` and alias directives
    // apart from regular usings even when the root segment matches.
    private static string GroupKeyOf(
        UsingDirectiveSyntax usingDirective)
        => $"{AlphabetizeUsingsRewriter.BlockKindOf(usingDirective)}:{FirstSegmentOf(usingDirective)}";

    private static string FirstSegmentOf(
        UsingDirectiveSyntax usingDirective)
    {
        var nameSyntax
            = usingDirective.Name;

        while (nameSyntax is QualifiedNameSyntax qualifiedName)
        {
            nameSyntax
                = qualifiedName.Left;
        }

        return (nameSyntax as IdentifierNameSyntax)
            ?.Identifier
            .ValueText
            ?? nameSyntax?.ToString()
            ?? string.Empty;
    }

    private static bool GroupBoundaryRequiresBlankLine(
        string groupKey,
        string? previousGroupKey,
        bool separateGroups)
        => separateGroups
        && previousGroupKey is not null
        && groupKey != previousGroupKey;
}
