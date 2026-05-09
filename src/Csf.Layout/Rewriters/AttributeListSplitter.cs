using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Splits each <see cref="AttributeListSyntax"/> with multiple attributes into one
/// list per attribute, preserving the target specifier on every split. This is the
/// syntactic precondition for spec § 4.6 + § 4.9 ("each attribute on its own line";
/// "no <c>[A][B]</c> inline"): once split, <see cref="Visitors.AttributeVisitor"/>
/// renders one bracket pair per line, and <see cref="Csf.Cli.RoundTripCheck"/> sees
/// the rewritten tree (not the original) so structural equivalence holds.
/// </summary>
internal sealed class AttributeListSplitter : CSharpSyntaxRewriter
{
    public static T Split<T>(T node) where T : SyntaxNode
        => (T)new AttributeListSplitter().Visit(node);

    // We override every host of an `AttributeLists` collection because Roslyn's
    // VisitAttributeList hook returns one node, not many — so a per-list "split into
    // N" rewrite has to happen at the parent. Hosts covered here: every
    // TypeDeclarationSyntax subtype. Members (methods, properties, …) gain hosts as
    // their visitors land in later Phase A tasks.
    public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node)
        => base.VisitClassDeclaration(node.WithAttributeLists(SplitLists(node.AttributeLists)));

    public override SyntaxNode? VisitInterfaceDeclaration(InterfaceDeclarationSyntax node)
        => base.VisitInterfaceDeclaration(node.WithAttributeLists(SplitLists(node.AttributeLists)));

    public override SyntaxNode? VisitRecordDeclaration(RecordDeclarationSyntax node)
        => base.VisitRecordDeclaration(node.WithAttributeLists(SplitLists(node.AttributeLists)));

    public override SyntaxNode? VisitStructDeclaration(StructDeclarationSyntax node)
        => base.VisitStructDeclaration(node.WithAttributeLists(SplitLists(node.AttributeLists)));

    private static void AppendSplitList(List<AttributeListSyntax> splitLists, AttributeListSyntax attributeList)
    {
        if (attributeList.Attributes.Count <= 1)
        {
            splitLists.Add(attributeList);
            return;
        }

        foreach (var attribute in attributeList.Attributes)
        {
            splitLists.Add(SyntaxFactory.AttributeList(
                attributeList.Target,
                SyntaxFactory.SingletonSeparatedList(attribute)));
        }
    }

    private static bool HasMultiAttributeList(SyntaxList<AttributeListSyntax> lists)
        => lists.Any(static l => l.Attributes.Count > 1);

    private static SyntaxList<AttributeListSyntax> SplitLists(SyntaxList<AttributeListSyntax> lists)
    {
        if (!HasMultiAttributeList(lists))
        {
            return lists;
        }

        var splitLists = new List<AttributeListSyntax>();
        foreach (var attributeList in lists)
        {
            AppendSplitList(splitLists, attributeList);
        }
        return SyntaxFactory.List(splitLists);
    }
}
