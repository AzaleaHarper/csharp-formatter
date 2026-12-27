using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Sorts modifier lists into the spec's order (spec § 12); a keyword outside it
/// (<c>partial</c>) keeps its place at the end. <c>closed</c> sits with <c>abstract</c>,
/// which it implies.
/// </summary>
public sealed class ModifierOrderRewriter
    : CommentKeepingRewriter
{
    private static readonly Dictionary<SyntaxKind, int> Rank
        = BuildRank();

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
        => base.VisitClassDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitConstructorDeclaration(
        ConstructorDeclarationSyntax node)
        => base.VisitConstructorDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitConversionOperatorDeclaration(
        ConversionOperatorDeclarationSyntax node)
        => base.VisitConversionOperatorDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitDelegateDeclaration(
        DelegateDeclarationSyntax node)
        => base.VisitDelegateDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
        => base.VisitEnumDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitEventDeclaration(
        EventDeclarationSyntax node)
        => base.VisitEventDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitEventFieldDeclaration(
        EventFieldDeclarationSyntax node)
        => base.VisitEventFieldDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitFieldDeclaration(
        FieldDeclarationSyntax node)
        => base.VisitFieldDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitIndexerDeclaration(
        IndexerDeclarationSyntax node)
        => base.VisitIndexerDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
        => base.VisitInterfaceDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
        => base.VisitMethodDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitOperatorDeclaration(
        OperatorDeclarationSyntax node)
        => base.VisitOperatorDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitPropertyDeclaration(
        PropertyDeclarationSyntax node)
        => base.VisitPropertyDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
        => base.VisitRecordDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
        => base.VisitStructDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
        => base.VisitUnionDeclaration(
            node.WithModifiers(
                Sort(node.Modifiers)));

    private static Dictionary<SyntaxKind, int> BuildRank()
    {
        SyntaxKind[] order
            =
            [
                SyntaxKind.PublicKeyword,
                SyntaxKind.InternalKeyword,
                SyntaxKind.ProtectedKeyword,
                SyntaxKind.PrivateKeyword,
                SyntaxKind.VirtualKeyword,
                SyntaxKind.ExternKeyword,
                SyntaxKind.OverrideKeyword,
                SyntaxKind.AbstractKeyword,
                SyntaxKind.ClosedKeyword,
                SyntaxKind.NewKeyword,
                SyntaxKind.StaticKeyword,
                SyntaxKind.AsyncKeyword,
                SyntaxKind.SealedKeyword,
                SyntaxKind.UnsafeKeyword,
                SyntaxKind.VolatileKeyword,
                SyntaxKind.ReadOnlyKeyword,
                SyntaxKind.FileKeyword,
                SyntaxKind.RequiredKeyword,
            ];

        return order
            .Select(
                (kind,
                 index) => (kind,
                            index))
            .ToDictionary(
                pair => pair.kind,
                pair => pair.index);
    }

    internal static bool IsModifier(
        SyntaxKind kind)
        => Rank.ContainsKey(kind);

    private static int RankOf(
        SyntaxToken modifier)
        => Rank.TryGetValue(
            modifier.Kind(),
            out int rank)
        ? rank
        : int.MaxValue;

    private static SyntaxTokenList Sort(
        SyntaxTokenList modifiers)
    {
        // A modifier an `#if` switches must not leave its branch.
        if (modifiers.Count < 2
            || modifiers
                .Skip(1)
                .Any(HasDirectiveAbove))
        {
            return modifiers;
        }

        var inOrder
            = modifiers
                .Select(
                    (token,
                     index) => (token,
                                index))
                .OrderBy(
                    pair => RankOf(pair.token))
                .ThenBy(pair => pair.index)
                .Select(pair => pair.index)
                .ToArray();

        if (inOrder.SequenceEqual(
            Enumerable.Range(
                0,
                modifiers.Count)))
        {
            return modifiers;
        }

        // Each token carries its own trivia, so a bare reorder would drag the list's
        // leading trivia into the middle and double the spaces between modifiers. A comment
        // goes with the modifier it was written beside; what stands above the list and after
        // it stays there.
        var last
            = modifiers.Count - 1;

        var sorted
            = inOrder.Select(
                (from,
                 to) => modifiers[from]
                     .WithLeadingTrivia(
                         (to == 0
                             ? modifiers[0].LeadingTrivia
                             : default)
                             .AddRange(
                                 from == 0
                                     ? default
                                     : WithComments(
                                         modifiers[from].LeadingTrivia)))
                     .WithTrailingTrivia(
                         (from == last
                             ? default
                             : WithComments(modifiers[from].TrailingTrivia))
                             .AddRange(
                                 to == last
                                     ? modifiers[last].TrailingTrivia
                                     : SyntaxFactory.TriviaList(
                                         SyntaxFactory.Space))));

        return SyntaxFactory.TokenList(sorted);
    }

    private static bool HasDirectiveAbove(
        SyntaxToken modifier)
        => modifier
            .LeadingTrivia
            .Any(trivia => trivia.IsDirective);

    private static SyntaxTriviaList WithComments(
        SyntaxTriviaList triviaList)
        => triviaList.Any(CommentTrivia.IsAny)
        ? triviaList
        : default;
}
