using Csf.Domain;
using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a run of using directives, one per line in tree order
/// (<see cref="AlphabetizeUsingsRewriter"/> has already sorted them, spec § 6), with a blank
/// line at a group boundary when <c>dotnet_separate_import_directive_groups</c> asks for one.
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

            items
                .Add(
                    CommentVisitor
                        .BuildLeading(
                            usingDirective));

            // WithoutTrivia first: the leading comments were emitted above, and NormalizeSpacing
            // would keep them in the text, rendering every file-top comment twice. TrimEnd
            // drops the newline NormalizeSpacing appends.
            items
                .Add(
                    new DocText(
                        usingDirective
                            .WithoutTrivia()
                            .NormalizeSpacing()
                            .ToFullString()
                            .TrimEnd()));

            items
                .Add(
                    DocLine.Hard);

            previousGroupKey
                = groupKey;
        }

        return new DocConcat(
            items);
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

    private static bool GroupBoundaryRequiresBlankLine(
        string groupKey,
        string? previousGroupKey,
        bool separateGroups)
        => separateGroups
            && previousGroupKey is not null
            && groupKey != previousGroupKey;
}
