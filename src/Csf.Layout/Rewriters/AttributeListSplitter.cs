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
        => (T)new AttributeListSplitter().Visit(node)!;

    // Single dispatch point for every attribute host. We pattern-match on
    // MemberDeclarationSyntax (the abstract base shared by all member kinds —
    // TypeDecl, MethodDecl, PropertyDecl, FieldDecl, CtorDecl, EventDecl,
    // IndexerDecl, OperatorDecl, ConversionOperatorDecl, DestructorDecl,
    // EnumDecl, EnumMemberDecl, DelegateDecl, GlobalStatement) which exposes
    // both `AttributeLists` and a virtual `WithAttributeLists`. One branch
    // here covers ~15 syntax kinds, so future Phase A tasks (Methods,
    // Properties, Fields, Ctors, …) inherit splitter support without
    // touching this file.
    //
    // TODO: Hosts NOT covered by MemberDeclarationSyntax need their own
    // arms when their visitors land:
    //   * CompilationUnitSyntax (assembly attributes) — Task 22.
    //   * ParameterSyntax (parameter attributes) — Task 6.
    //   * TypeParameterSyntax (type-parameter attributes) — Task 20.
    //   * AccessorDeclarationSyntax (accessor attributes) — Task 7.
    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        if (node is MemberDeclarationSyntax member && HasMultiAttributeList(member.AttributeLists))
        {
            node = member.WithAttributeLists(SplitLists(member.AttributeLists));
        }
        return base.Visit(node);
    }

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
