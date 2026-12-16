using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a namespace declaration in either form: file-scoped
/// (<c>namespace Foo;</c>) and block-scoped (<c>namespace Foo { … }</c>).
/// <see cref="Rewriters.FileScopedNamespaceRewriter"/> turns a lone block-scoped
/// namespace into the file-scoped form (spec § 4.6) before layout; the block-scoped
/// form remains for the files where the grammar disallows that.
/// </summary>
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

        // A using after a file-scoped namespace declaration is scoped to that
        // namespace, so its resolution must be preserved: render it here, below
        // `namespace X;`, rather than relocating it to the compilation unit (which
        // would rebind it at global scope). Separated by one blank line, mirroring
        // the compilation-unit usings block.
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

            // A blank line separates every sibling top-level
            // type declaration. Each member visitor already emits its own trailing
            // hard line, so a blank line BEFORE each member after the first produces
            // exactly one visually blank line between them.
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
    /// A block-scoped namespace without the hard line a top-level member ends with. Nested in
    /// another block-scoped namespace (<c>namespace A { namespace B { } }</c>, legal C# that
    /// was refused as an unsupported member kind, audit RF2, 2026-12-13) it is a member like a
    /// type, and the enclosing member list places the lines around it.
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
                // Leading trivia of the close brace catches a directive or comment
                // stranded between the last member and the namespace's `}` — e.g. an
                // `#endregion` opened around the namespace's types. Mirrors the
                // identical handling on a type's close brace in TypeVisitor; without
                // it the directive is dropped and the render fails to round-trip
                // (an `#endregion` with no `#region`, CS1038).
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
    /// The namespace's name on one line, as a using directive's is (spec § 4.3): the
    /// whitespace between its tokens normalized, so a name the source broke after a dot
    /// (<c>namespace A.B.</c> above <c>    C;</c>) joins its line instead of keeping the
    /// source's break, which <c>Name.ToString()</c> kept.
    /// </summary>
    private static string NameText(
        BaseNamespaceDeclarationSyntax ns)
        => NormalizedText
            .FlatText(
                ns.Name);

    private static DocConcat BuildIndentedMembers(
        NamespaceDeclarationSyntax ns)
    {
        // Block-scoped namespace renders members one indent in; emit a hard line
        // before each so they land on their own line at the indented level. The
        // first hard line moves us off the open-brace line. The member visitors'
        // *AsMember entry points skip the trailing hard line that's reserved for
        // top-level members — otherwise we'd get a spurious blank line above `}`.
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

        // A blank line separates every sibling top-level type.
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
