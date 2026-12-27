using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a file-scoped or block-scoped namespace.
/// </summary>
/// <remarks>
/// <see cref="Rewriters.FileScopedNamespaceRewriter"/> has already converted every namespace
/// spec § 6 allows, so the block form reaches here only where that was refused.
/// </remarks>
internal static class NamespaceVisitor
{
    public static Doc Build(
        BaseNamespaceDeclarationSyntax ns)
        => ns switch
        {
            FileScopedNamespaceDeclarationSyntax fileScoped => BuildFileScoped(
                fileScoped),
            NamespaceDeclarationSyntax blockScoped => BuildBlockScoped(
                blockScoped),
            _ => throw new NotImplementedException(
                $"Namespace kind {ns.GetType().Name} is unrecognized."),
        };

    private static DocConcat BuildFileScoped(
        FileScopedNamespaceDeclarationSyntax fileScoped)
    {
        List<Doc> items
            = new()
            {
                CommentVisitor.BuildLeading(fileScoped),
                AttributeVisitor.Build(fileScoped.AttributeLists),
                new DocText(
                    $"{ModifierText(fileScoped)}namespace {NameText(fileScoped)};"),
                // The comment at the end of the `namespace X;` line stays there (spec § 6).
                CommentVisitor.BuildTrailing(fileScoped.SemicolonToken),
                DocLine.Hard,
            };

        // A using inside a file-scoped namespace binds in that namespace; moving it to the
        // compilation unit would rebind it at global scope.
        if (fileScoped
            .Externs
            .Count
            + fileScoped
                .Usings
                .Count
            > 0)
        {
            items.Add(DocLine.Hard);

            items.Add(
                UsingsVisitor.Build(
                    fileScoped.Externs,
                    fileScoped.Usings));
        }

        if (fileScoped
            .Members
            .Count
            > 0)
        {
            items.Add(DocLine.Hard);

            // Each member visitor emits its own trailing hard line, so a blank line before
            // each member after the first yields exactly one blank line between them.
            for (var index = 0;
                 index
                     < fileScoped
                         .Members
                         .Count;
                 index++)
            {
                if (index > 0)
                {
                    items.Add(LayoutConstants.BlankLine());
                }

                items.Add(
                    BuildNamespaceMember(fileScoped.Members[index]));
            }
        }

        return new DocConcat(items);
    }

    private static Doc BuildNamespaceMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            DelegateDeclarationSyntax @delegate => DelegateVisitor.Build(
                @delegate),
            EnumDeclarationSyntax @enum => EnumVisitor.Build(@enum),
            TypeDeclarationSyntax type => TypeVisitor.Build(type),
            _ => TypeVisitor.BuildMember(member),
        };

    private static DocConcat BuildBlockScoped(
        NamespaceDeclarationSyntax ns)
        => new(
            [
                BuildBlockScopedAsMember(ns),
                DocLine.Hard,
            ]);

    /// <summary>
    /// A block-scoped namespace without the trailing hard line of a top-level member: nested
    /// in another namespace it is a member like a type, and the enclosing member list places
    /// the lines around it.
    /// </summary>
    private static DocConcat BuildBlockScopedAsMember(
        NamespaceDeclarationSyntax ns)
    {
        List<Doc> items
            = new()
            {
                CommentVisitor.BuildLeading(ns),
                AttributeVisitor.Build(ns.AttributeLists),
                new DocText($"{ModifierText(ns)}namespace {NameText(ns)}"),
                // The comments at the end of the header's line, of the `{` line and of the
                // `}` line stay there (spec § 6).
                CommentVisitor.BuildSameLineTrailing(
                    ns
                        .OpenBraceToken
                        .GetPreviousToken()),
                DocLine.Hard,
                new DocText("{"),
                CommentVisitor.BuildSameLineTrailing(ns.OpenBraceToken),
                new DocIndent(
                    1,
                    BuildIndentedMembers(ns)),
                DocLine.Hard,
                // A directive or comment between the last member and `}` (an `#endregion`
                // closing a region around the types) sits in the close brace's leading
                // trivia; dropping it would leave an unmatched `#region` (CS1038).
                CommentVisitor.BuildLeading(ns.CloseBraceToken),
                new DocText("}"),
                TypeVisitor.StraySemicolon(ns.SemicolonToken),
                CommentVisitor.BuildTrailing(ns),
            };

        return new DocConcat(items);
    }

    // Neither modifiers nor attributes compile on a namespace (CS1671), but both parse.
    private static string ModifierText(
        BaseNamespaceDeclarationSyntax ns)
        => string.Concat(
            ns
                .Modifiers
                .Select(modifier => $"{modifier.ValueText} "));

    /// <summary>
    /// The name on one line (spec § 6): <c>Name.ToString()</c> would keep a break the source
    /// made after a dot.
    /// </summary>
    private static string NameText(
        BaseNamespaceDeclarationSyntax ns)
        => NormalizedText.FlatText(ns.Name);

    private static DocConcat BuildIndentedMembers(
        NamespaceDeclarationSyntax ns)
    {
        // The *AsMember entry points omit the trailing hard line a top-level member ends
        // with; emitting it here would put a blank line above `}`.
        List<Doc> items
            = new(
                (ns
                    .Usings
                    .Count
                    + ns
                        .Members
                        .Count)
                    * 2);

        if (ns
            .Externs
            .Count
            + ns
                .Usings
                .Count
            > 0)
        {
            items.Add(DocLine.Hard);

            items.Add(
                UsingsVisitor.Build(
                    ns.Externs,
                    ns.Usings));
        }

        for (var index = 0;
             index
                 < ns
                     .Members
                     .Count;
             index++)
        {
            if (index > 0)
            {
                items.Add(LayoutConstants.BlankLine());
            }

            items.Add(DocLine.Hard);

            items.Add(
                BuildNamespaceMemberAsBlock(ns.Members[index]));
        }

        return new DocConcat(items);
    }

    private static Doc BuildNamespaceMemberAsBlock(
        MemberDeclarationSyntax member)
        => member switch
        {
            DelegateDeclarationSyntax @delegate => DelegateVisitor
                .BuildAsMember(@delegate),
            EnumDeclarationSyntax @enum => EnumVisitor.BuildAsMember(@enum),
            NamespaceDeclarationSyntax nested => BuildBlockScopedAsMember(
                nested),
            TypeDeclarationSyntax type => TypeVisitor.BuildAsMember(type),
            _ => TypeVisitor.BuildMember(member),
        };
}
