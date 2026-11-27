using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Adds the implicit access modifier explicitly to types (<c>internal</c>) and members
/// (<c>private</c>). Spec § 4.6 row "Explicit access modifier".
/// Skip cases: interface members, enum members, static ctors / finalizers / operators
/// (no access slot), explicit-interface implementations.
/// </summary>
public sealed class ExplicitAccessRewriter
    : CSharpSyntaxRewriter
{
    private static readonly SyntaxKind[] AccessKinds =
    [
        SyntaxKind.PublicKeyword,
        SyntaxKind.InternalKeyword,
        SyntaxKind.ProtectedKeyword,
        SyntaxKind.PrivateKeyword,
    ];

    // The access keyword is inserted into Modifiers, which follows AttributeLists.
    // Anchor on the first non-attribute token (first modifier, else the keyword /
    // return-type token) so an attributed declaration keeps its attribute and doc
    // comment in place — anchoring on GetFirstToken() would relocate the `[`'s
    // leading trivia past the attribute.
    private static SyntaxToken FirstNonAttributeToken(
        MemberDeclarationSyntax node)
        => node.AttributeLists.Count == 0
            ? node
                .GetFirstToken()
            : node
                .AttributeLists[^1]
                .GetLastToken()
                .GetNextToken();

    // A `file`-local type cannot carry an accessibility modifier (CS9052), and a `partial`
    // type may declare its accessibility on a sibling declaration in another file — adding
    // one here risks conflicting with that sibling (CS0262). csf processes files
    // independently, so it cannot coordinate partials; in both cases leave the access slot
    // implicit.
    private static bool ForbidsExplicitAccess(
        SyntaxTokenList modifiers)
        => modifiers
            .Any(
                t =>
                    t
                        .IsKind(
                            SyntaxKind.FileKeyword)
                    || t
                        .IsKind(
                            SyntaxKind.PartialKeyword));

    private static bool HasAccessModifier(
        SyntaxTokenList modifiers)
        => modifiers
            .Any(t => AccessKinds.Contains(t.Kind()));

    private static bool HasExplicitInterfaceSpec(
        MemberDeclarationSyntax member)
        => member switch
        {
            EventDeclarationSyntax e => e
                .ExplicitInterfaceSpecifier is not null,
            IndexerDeclarationSyntax i => i
                .ExplicitInterfaceSpecifier is not null,
            MethodDeclarationSyntax m => m
                .ExplicitInterfaceSpecifier is not null,
            PropertyDeclarationSyntax p => p
                .ExplicitInterfaceSpecifier is not null,
            _ => false,
        };

    private static bool HasStaticModifier(
        SyntaxTokenList modifiers)
        => modifiers
            .Any(t => t.IsKind(SyntaxKind.StaticKeyword));

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
        => base
            .VisitClassDeclaration(
                WithExplicitAccess(
                    SyntaxKind.InternalKeyword,
                    node));

    public override SyntaxNode? VisitConstructorDeclaration(
        ConstructorDeclarationSyntax node)
        => HasStaticModifier(
            node.Modifiers)
            ? base
                .VisitConstructorDeclaration(
                    node)
            : base
                .VisitConstructorDeclaration(
                    WithExplicitAccess(
                        SyntaxKind.PrivateKeyword,
                        node));

    public override SyntaxNode? VisitConversionOperatorDeclaration(
        ConversionOperatorDeclarationSyntax node)
        => base
            .VisitConversionOperatorDeclaration(
                node); // operators have no access slot

    public override SyntaxNode? VisitDelegateDeclaration(
        DelegateDeclarationSyntax node)
        => WithExplicitAccess(SyntaxKind.InternalKeyword, node);

    public override SyntaxNode? VisitDestructorDeclaration(
        DestructorDeclarationSyntax node)
        => base
            .VisitDestructorDeclaration(
                node); // finalizers have no access slot

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
        => WithExplicitAccess(SyntaxKind.InternalKeyword, node); // enum members keep no access

    public override SyntaxNode? VisitEventDeclaration(
        EventDeclarationSyntax node)
        => HasExplicitInterfaceSpec(
            node)
            ? base
                .VisitEventDeclaration(
                    node)
            : base
                .VisitEventDeclaration(
                    WithExplicitAccess(
                        SyntaxKind.PrivateKeyword,
                        node));

    public override SyntaxNode? VisitEventFieldDeclaration(
        EventFieldDeclarationSyntax node)
        => base
            .VisitEventFieldDeclaration(
                WithExplicitAccess(
                    SyntaxKind.PrivateKeyword,
                    node));

    public override SyntaxNode? VisitFieldDeclaration(
        FieldDeclarationSyntax node)
        => base
            .VisitFieldDeclaration(
                WithExplicitAccess(
                    SyntaxKind.PrivateKeyword,
                    node));

    public override SyntaxNode? VisitIndexerDeclaration(
        IndexerDeclarationSyntax node)
        => HasExplicitInterfaceSpec(
            node)
            ? base
                .VisitIndexerDeclaration(
                    node)
            : base
                .VisitIndexerDeclaration(
                    WithExplicitAccess(
                        SyntaxKind.PrivateKeyword,
                        node));

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
        // The interface itself gets internal; its members keep their implicit
        // public, so we deliberately do not descend into them.
        => WithExplicitAccess(SyntaxKind.InternalKeyword, node);

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
        => HasExplicitInterfaceSpec(
            node)
            ? base
                .VisitMethodDeclaration(
                    node)
            : base
                .VisitMethodDeclaration(
                    WithExplicitAccess(
                        SyntaxKind.PrivateKeyword,
                        node));

    public override SyntaxNode? VisitOperatorDeclaration(
        OperatorDeclarationSyntax node)
        => base
            .VisitOperatorDeclaration(
                node); // operators must be public static — no slot

    public override SyntaxNode? VisitPropertyDeclaration(
        PropertyDeclarationSyntax node)
        => HasExplicitInterfaceSpec(
            node)
            ? base
                .VisitPropertyDeclaration(
                    node)
            : base
                .VisitPropertyDeclaration(
                    WithExplicitAccess(
                        SyntaxKind.PrivateKeyword,
                        node));

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
        => base
            .VisitRecordDeclaration(
                WithExplicitAccess(
                    SyntaxKind.InternalKeyword,
                    node));

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
        => base
            .VisitStructDeclaration(
                WithExplicitAccess(
                    SyntaxKind.InternalKeyword,
                    node));

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
        => base
            .VisitUnionDeclaration(
                WithExplicitAccess(
                    SyntaxKind.InternalKeyword,
                    node));

    private static T WithExplicitAccess<T>(
        SyntaxKind accessKind,
        T node)
        where T : MemberDeclarationSyntax
    {
        if (HasAccessModifier(node.Modifiers)
            || ForbidsExplicitAccess(node.Modifiers))
        {
            return node;
        }

        // Move the anchor token's leading trivia (indentation, blank lines, doc
        // comments) onto the new access keyword and clear it from its old home
        // so it is never duplicated.
        var anchorToken
            = FirstNonAttributeToken(
                node);

        var accessToken
            = SyntaxFactory
                .Token(
                    accessKind)
                .WithLeadingTrivia(
                    anchorToken.LeadingTrivia)
                .WithTrailingTrivia(
                    SyntaxFactory.Space);

        node
            = node
                .ReplaceToken(
                    anchorToken,
                    anchorToken.WithLeadingTrivia());

        return (T)node
            .WithModifiers(
                node
                    .Modifiers
                    .Insert(
                        0,
                        accessToken));
    }
}
