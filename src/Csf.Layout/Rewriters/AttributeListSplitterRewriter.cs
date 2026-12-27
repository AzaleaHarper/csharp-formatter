using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Splits an attribute list of several attributes into one list per attribute, the target
/// specifier repeated, so that <see cref="Visitors.AttributeVisitor"/> renders one bracket
/// pair per line (spec § 6).
/// </summary>
public sealed class AttributeListSplitterRewriter
    : CommentKeepingRewriter
{
    public static T Split<T>(
        T node)
        where T : SyntaxNode
        => (T)new AttributeListSplitterRewriter()
            .Visit(node)!;

    // MemberDeclarationSyntax covers every member kind in one arm. The attribute lists of a
    // parameter, a type parameter or a lambda stay on its line and are not split.
    public override SyntaxNode? Visit(
        SyntaxNode? node)
        => base.Visit(
            node switch
            {
                AccessorDeclarationSyntax accessor
                    when HasMultiAttributeList(accessor.AttributeLists)
                    => accessor.WithAttributeLists(
                        SplitLists(accessor.AttributeLists)),
                CompilationUnitSyntax unit
                    when HasMultiAttributeList(unit.AttributeLists)
                    => unit.WithAttributeLists(
                        SplitLists(unit.AttributeLists)),
                LocalFunctionStatementSyntax function
                    when HasMultiAttributeList(function.AttributeLists)
                    => function.WithAttributeLists(
                        SplitLists(function.AttributeLists)),
                MemberDeclarationSyntax member
                    when HasMultiAttributeList(member.AttributeLists)
                    => member.WithAttributeLists(
                        SplitLists(member.AttributeLists)),
                _ => node,
            });

    private static bool HasMultiAttributeList(
        SyntaxList<AttributeListSyntax> lists)
        => lists.Any(IsSplit);

    private static SyntaxList<AttributeListSyntax> SplitLists(
        SyntaxList<AttributeListSyntax> lists)
    {
        List<AttributeListSyntax> attributeListSyntaxList
            = new();

        foreach (var attributeList in lists)
        {
            AppendSplitList(
                attributeList,
                attributeListSyntaxList);
        }

        return SyntaxFactory.List(attributeListSyntaxList);
    }

    // Every comment survives once, in order: the first list keeps the original `[` and
    // what is above it, the last keeps the original `]` and what follows, a comment ending
    // the line after a comma follows that attribute's `]`, and a comment before an attribute
    // goes before its `[`. The repeated target carries none of its comments, which stay on
    // the first list.
    private static void AppendSplitList(
        AttributeListSyntax attributeList,
        List<AttributeListSyntax> attributeListSyntaxList)
    {
        if (!IsSplit(attributeList))
        {
            attributeListSyntaxList.Add(attributeList);

            return;
        }

        var attributes
            = attributeList.Attributes;

        var lastIndex
            = attributes.Count - 1;

        for (var index = 0;
             index <= lastIndex;
             index++)
        {
            var attribute
                = attributes[index];

            var openBracket
                = index == 0
                ? attributeList.OpenBracketToken
                : SyntaxFactory.Token(SyntaxKind.OpenBracketToken)
                    .WithLeadingTrivia(
                        SplitTrivia.Before(
                            attribute,
                            attributes.GetSeparator(
                                index - 1)));

            var closeBracket
                = index == lastIndex
                ? attributeList.CloseBracketToken
                : SyntaxFactory.Token(SyntaxKind.CloseBracketToken)
                    .WithTrailingTrivia(
                        SplitTrivia.After(
                            attributes.GetSeparator(index)));

            attributeListSyntaxList.Add(
                SyntaxFactory.AttributeList(
                    openBracket,
                    index == 0
                        ? attributeList.Target
                        : SplitTrivia.WithoutComments(attributeList.Target),
                    SyntaxFactory.SingletonSeparatedList(
                        index == 0
                            ? attribute
                            : attribute.WithLeadingTrivia(
                                SyntaxTriviaList.Empty)),
                    closeBracket));
        }
    }

    private static bool IsSplit(
        AttributeListSyntax list)
        => list
            .Attributes
            .Count
        > 1
        && !ConditionalDirectives.Cut(list.Attributes);
}
