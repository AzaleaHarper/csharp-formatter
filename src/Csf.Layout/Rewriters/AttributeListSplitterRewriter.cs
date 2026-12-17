using System.Diagnostics.CodeAnalysis;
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
    : CSharpSyntaxRewriter
{
    public static T Split<T>(
        T node)
        where T : SyntaxNode
        => (T)new AttributeListSplitterRewriter()
            .Visit(
                node)!;

    // MemberDeclarationSyntax covers every member kind in one arm. Attribute lists on a
    // compilation unit, parameter, type parameter or accessor are not split and reach the
    // layout as written.
    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (IsMemberWithGroupedAttributes(
            out var member,
            node))
        {
            node
                = SplitMember(
                    member);
        }

        return base
            .Visit(
                node);
    }

    private static bool IsMemberWithGroupedAttributes(
        [NotNullWhen(true)] out MemberDeclarationSyntax? member,
        SyntaxNode? node)
    {
        if (node is MemberDeclarationSyntax candidate
            && HasMultiAttributeList(
                candidate
                    .AttributeLists))
        {
            member
                = candidate;

            return true;
        }

        member
            = null;

        return false;
    }

    private static bool HasMultiAttributeList(
        SyntaxList<AttributeListSyntax> lists)
        => lists
            .Any(
                static l => l.Attributes.Count > 1);

    private static MemberDeclarationSyntax SplitMember(
        MemberDeclarationSyntax member)
        => member
            .WithAttributeLists(
                SplitLists(
                    member
                        .AttributeLists));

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

        return SyntaxFactory
            .List(
                attributeListSyntaxList);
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
        if (attributeList.Attributes.Count <= 1)
        {
            attributeListSyntaxList
                .Add(
                    attributeList);

            return;
        }

        var attributes
            = attributeList
                .Attributes;

        var lastIndex
            = attributes.Count - 1;

        for (
            var index = 0;
            index <= lastIndex;
            index++)
        {
            var attribute
                = attributes[index];

            var openBracket
                = index == 0
                    ? attributeList
                        .OpenBracketToken
                    : SyntaxFactory
                        .Token(
                            SyntaxKind.OpenBracketToken)
                        .WithLeadingTrivia(
                            SplitTrivia
                                .Before(
                                    attribute,
                                    attributes
                                        .GetSeparator(
                                            index - 1)));

            var closeBracket
                = index == lastIndex
                    ? attributeList
                        .CloseBracketToken
                    : SyntaxFactory
                        .Token(
                            SyntaxKind.CloseBracketToken)
                        .WithTrailingTrivia(
                            SplitTrivia
                                .After(
                                    attributes
                                        .GetSeparator(
                                            index)));

            attributeListSyntaxList
                .Add(
                    SyntaxFactory
                        .AttributeList(
                            openBracket,
                            index == 0
                                ? attributeList
                                    .Target
                                : SplitTrivia
                                    .WithoutComments(
                                        attributeList
                                            .Target),
                            SyntaxFactory
                                .SingletonSeparatedList(
                                    index == 0
                                        ? attribute
                                        : attribute
                                            .WithLeadingTrivia(
                                                SyntaxTriviaList.Empty)),
                            closeBracket));
        }
    }
}
