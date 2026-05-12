using Csf.Domain;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Visitors;

/// <summary>
/// Builds Doc IR for a file-scoped namespace plus its types. Plan 1: file-scoped only.
/// Block-scoped namespaces will be rewritten to file-scoped by a Plan 3 rewriter; this
/// visitor refuses them for now.
/// </summary>
internal static class NamespaceVisitor
{
    public static Doc Build(BaseNamespaceDeclarationSyntax ns)
    {
        if (ns is not FileScopedNamespaceDeclarationSyntax fileScoped)
        {
            throw new NotImplementedException(
                "Block-scoped namespaces are out of scope for Plan 1; Plan 3 adds the rewriter.");
        }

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

    private static Doc BuildNamespaceMember(MemberDeclarationSyntax member) => member switch
    {
        DelegateDeclarationSyntax @delegate => DelegateVisitor.Build(@delegate),
        EnumDeclarationSyntax @enum => EnumVisitor.Build(@enum),
        TypeDeclarationSyntax type => TypeVisitor.Build(type),
        _ => throw new NotImplementedException(
            $"Member kind {member.GetType().Name} is Plan 3+ scope."),
    };
}
