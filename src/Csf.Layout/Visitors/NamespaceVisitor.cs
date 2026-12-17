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
            _ =>
                throw new NotImplementedException(
                    $"Namespace kind {ns.GetType().Name} is unrecognized."),
        };

    private static DocConcat BuildFileScoped(
        FileScopedNamespaceDeclarationSyntax fileScoped)
    {
        List<Doc> items
            = new()
            {
                CommentVisitor
                    .BuildLeading(
                        fileScoped),
                new DocText(
                    $"namespace {NameText(
                        fileScoped)};"),
                DocLine.Hard,
            };

        // A using inside a file-scoped namespace binds in that namespace; moving it to the
        // compilation unit would rebind it at global scope.
        if (fileScoped.Usings.Count > 0)
        {
            items
                .Add(
                    DocLine.Hard);

            items
                .Add(
                    UsingsVisitor
                        .Build(
                            fileScoped.Usings));
        }

        if (fileScoped.Members.Count > 0)
        {
            items
                .Add(
                    DocLine.Hard);

            // Each member visitor emits its own trailing hard line, so a blank line before
            // each member after the first yields exactly one blank line between them.
            for (
                var index = 0;
                index < fileScoped.Members.Count;
                index++)
            {
                if (index > 0)
                {
                    items
                        .Add(
                            LayoutConstants.BlankLine());
                }

                items
                    .Add(
                        BuildNamespaceMember(
                            fileScoped
                                .Members[index]));
            }
        }

        return new DocConcat(
            items);
    }

    private static Doc BuildNamespaceMember(
        MemberDeclarationSyntax member)
        => member switch
        {
            DelegateDeclarationSyntax @delegate =>
                DelegateVisitor
                    .Build(
                        @delegate),
            EnumDeclarationSyntax @enum =>
                EnumVisitor
                    .Build(
                        @enum),
            TypeDeclarationSyntax type =>
                TypeVisitor
                    .Build(
                        type),
            _ =>
                throw new NotImplementedException(
                    $"Member kind {member.GetType().Name} is not supported."),
        };

    private static DocConcat BuildBlockScoped(
        NamespaceDeclarationSyntax ns)
        => new(
            [
                BuildBlockScopedAsMember(
                    ns),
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
                CommentVisitor
                    .BuildLeading(
                        ns),
                new DocText(
                    $"namespace {NameText(
                        ns)}"),
                DocLine.Hard,
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildIndentedMembers(
                        ns)),
                DocLine.Hard,
                // A directive or comment between the last member and `}` (an `#endregion`
                // closing a region around the types) sits in the close brace's leading
                // trivia; dropping it would leave an unmatched `#region` (CS1038).
                CommentVisitor
                    .BuildLeading(
                        ns.CloseBraceToken),
                new DocText(
                    "}"),
                TypeVisitor
                    .StraySemicolon(
                        ns.SemicolonToken),
            };

        return new DocConcat(
            items);
    }

    /// <summary>
    /// The name on one line (spec § 6): <c>Name.ToString()</c> would keep a break the source
    /// made after a dot.
    /// </summary>
    private static string NameText(
        BaseNamespaceDeclarationSyntax ns)
        => NormalizedText
            .FlatText(
                ns.Name);

    private static DocConcat BuildIndentedMembers(
        NamespaceDeclarationSyntax ns)
    {
        // The *AsMember entry points omit the trailing hard line a top-level member ends
        // with; emitting it here would put a blank line above `}`.
        List<Doc> items
            = new(
                (ns.Usings.Count + ns.Members.Count) * 2);

        if (ns.Usings.Count > 0)
        {
            items
                .Add(
                    DocLine.Hard);

            items
                .Add(
                    UsingsVisitor
                        .Build(
                            ns.Usings));
        }

        for (
            var index = 0;
            index < ns.Members.Count;
            index++)
        {
            if (index > 0)
            {
                items
                    .Add(
                        LayoutConstants.BlankLine());
            }

            items
                .Add(
                    DocLine.Hard);

            items
                .Add(
                    BuildNamespaceMemberAsBlock(
                        ns
                            .Members[index]));
        }

        return new DocConcat(
            items);
    }

    private static Doc BuildNamespaceMemberAsBlock(
        MemberDeclarationSyntax member)
        => member switch
        {
            DelegateDeclarationSyntax @delegate =>
                DelegateVisitor
                    .BuildAsMember(
                        @delegate),
            EnumDeclarationSyntax @enum =>
                EnumVisitor
                    .BuildAsMember(
                        @enum),
            NamespaceDeclarationSyntax nested => BuildBlockScopedAsMember(
                nested),
            TypeDeclarationSyntax type =>
                TypeVisitor
                    .BuildAsMember(
                        type),
            _ =>
                throw new NotImplementedException(
                    $"Member kind {member.GetType().Name} is not supported."),
        };
}
