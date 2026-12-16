using Csf.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a namespace declaration in either form: file-scoped
/// (<c>namespace Foo;</c>) and block-scoped (<c>namespace Foo { … }</c>).
/// Plan 2 / Task 22 added the block-scoped form; Plan 3 will rewrite the
/// block-scoped form to file-scoped per spec § 4.6.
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
                new DocLine(
                    LineMode.Hard),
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
                    new DocLine(
                        LineMode.Hard));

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
                    new DocLine(
                        LineMode.Hard));

            // Plan 4 Task 24f gap 2: a blank line separates every sibling top-level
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
                    $"Member kind {member.GetType().Name} is Plan 3+ scope."),
        };

    private static DocConcat BuildBlockScoped(
        NamespaceDeclarationSyntax ns)
        => new(
            [
                BuildBlockScopedAsMember(
                    ns),
                new DocLine(
                    LineMode.Hard),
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
                new DocLine(
                    LineMode.Hard),
                new DocText(
                    "{"),
                new DocIndent(
                    1,
                    BuildIndentedMembers(
                        ns)),
                new DocLine(
                    LineMode.Hard),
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
        => ns
            .Name
            .WithoutTrivia()
            .NormalizeSpacing()
            .ToFullString()
            .Trim();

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
                    new DocLine(
                        LineMode.Hard));

            items
                .Add(
                    UsingsVisitor
                        .Build(
                            ns.Usings));
        }

        // Plan 4 Task 24f gap 2: a blank line separates every sibling top-level type.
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
                    new DocLine(
                        LineMode.Hard));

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
                    $"Member kind {member.GetType().Name} is Plan 3+ scope."),
        };
}
