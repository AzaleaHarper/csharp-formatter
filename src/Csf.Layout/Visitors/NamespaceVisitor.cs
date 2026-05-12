using Csf.Domain;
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
    public static Doc Build(BaseNamespaceDeclarationSyntax ns) => ns switch
    {
        FileScopedNamespaceDeclarationSyntax fileScoped => BuildFileScoped(fileScoped),
        NamespaceDeclarationSyntax blockScoped => BuildBlockScoped(blockScoped),
        _ => throw new NotImplementedException(
            $"Namespace kind {ns.GetType().Name} is unrecognized."),
    };

    private static DocConcat BuildBlockScoped(NamespaceDeclarationSyntax ns)
    {
        var items = new List<Doc>
        {
            CommentVisitor.BuildLeading(ns),
            new DocText($"namespace {ns.Name.ToString()}"),
            new DocLine(LineMode.Hard),
            new DocText("{"),
            new DocIndent(1, BuildIndentedMembers(ns)),
            new DocLine(LineMode.Hard),
            new DocText("}"),
            new DocLine(LineMode.Hard),
        };
        return new DocConcat(items);
    }

    private static DocConcat BuildFileScoped(FileScopedNamespaceDeclarationSyntax fileScoped)
    {
        var items = new List<Doc>
        {
            CommentVisitor.BuildLeading(fileScoped),
            new DocText($"namespace {fileScoped.Name.ToString()};"),
            new DocLine(LineMode.Hard),
        };

        if (fileScoped.Members.Count > 0)
        {
            items.Add(new DocLine(LineMode.Hard));
            foreach (var member in fileScoped.Members)
            {
                items.Add(BuildNamespaceMember(member));
            }
        }

        return new DocConcat(items);
    }

    private static DocConcat BuildIndentedMembers(NamespaceDeclarationSyntax ns)
    {
        // Block-scoped namespace renders members one indent in; emit a hard line
        // before each so they land on their own line at the indented level. The
        // first hard line moves us off the open-brace line. The member visitors'
        // *AsMember entry points skip the trailing hard line that's reserved for
        // top-level members — otherwise we'd get a spurious blank line above `}`.
        var items = new List<Doc>((ns.Usings.Count + ns.Members.Count) * 2);
        if (ns.Usings.Count > 0)
        {
            items.Add(new DocLine(LineMode.Hard));
            items.Add(UsingsVisitor.Build(ns.Usings));
        }
        foreach (var member in ns.Members)
        {
            items.Add(new DocLine(LineMode.Hard));
            items.Add(BuildNamespaceMemberAsBlock(member));
        }

        return new DocConcat(items);
    }

    private static Doc BuildNamespaceMember(MemberDeclarationSyntax member) => member switch
    {
        DelegateDeclarationSyntax @delegate => DelegateVisitor.Build(@delegate),
        EnumDeclarationSyntax @enum => EnumVisitor.Build(@enum),
        TypeDeclarationSyntax type => TypeVisitor.Build(type),
        _ => throw new NotImplementedException(
            $"Member kind {member.GetType().Name} is Plan 3+ scope."),
    };

    private static Doc BuildNamespaceMemberAsBlock(MemberDeclarationSyntax member) => member switch
    {
        DelegateDeclarationSyntax @delegate => DelegateVisitor.BuildAsMember(@delegate),
        EnumDeclarationSyntax @enum => EnumVisitor.BuildAsMember(@enum),
        TypeDeclarationSyntax type => TypeVisitor.BuildAsMember(type),
        _ => throw new NotImplementedException(
            $"Member kind {member.GetType().Name} is Plan 3+ scope."),
    };
}
