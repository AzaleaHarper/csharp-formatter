using System.Diagnostics.CodeAnalysis;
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
public sealed class AttributeListSplitterRewriter
    : CSharpSyntaxRewriter
{
    public static T Split<T>(
        T node)
        where T : SyntaxNode
        => (T)new AttributeListSplitterRewriter().Visit(node)!;

    /// <summary>
    /// Splits <c>[A, B, C]</c> into <c>[A]</c>, <c>[B]</c>, <c>[C]</c> keeping every comment
    /// once, in order (none dropped, none copied): the first list keeps the original
    /// <c>[</c> with everything above it (a doc comment, a <c>// note</c>), the last keeps
    /// the original <c>]</c> with everything after it, a comment ending the line after a
    /// comma (<c>[A, // note</c>) follows that attribute's <c>]</c>, and a comment before an
    /// attribute (an inline <c>/* label */</c> after the comma, or one on its own line)
    /// goes before that attribute's <c>[</c>. The target specifier is repeated on every
    /// list without its comments, which stay on the first.
    /// </summary>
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
                                        attributeList.Target),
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

    private static bool HasMultiAttributeList(
        SyntaxList<AttributeListSyntax> lists)
        => lists
            .Any(
                static l =>
                    l.Attributes.Count > 1);

    private static bool IsMemberWithGroupedAttributes(
        [NotNullWhen(true)] out MemberDeclarationSyntax? member,
        SyntaxNode? node)
    {
        if (node is MemberDeclarationSyntax candidate
            && HasMultiAttributeList(candidate.AttributeLists))
        {
            member
                = candidate;

            return true;
        }

        member
            = null;

        return false;
    }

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

    private static MemberDeclarationSyntax SplitMember(
        MemberDeclarationSyntax member)
        => member
            .WithAttributeLists(
                SplitLists(
                    member.AttributeLists));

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
    // TODO(@azalea): Hosts NOT covered by MemberDeclarationSyntax need their own
    // arms when their visitors land:
    //   * CompilationUnitSyntax (assembly attributes) — Task 22.
    //   * ParameterSyntax (parameter attributes) — Task 6.
    //   * TypeParameterSyntax (type-parameter attributes) — Task 20.
    //   * AccessorDeclarationSyntax (accessor attributes) — Task 7.
    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (IsMemberWithGroupedAttributes(out var member, node))
        {
            node
                = SplitMember(
                    member);
        }

        return base
            .Visit(
                node);
    }
}
