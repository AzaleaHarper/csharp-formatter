using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Makes the implicit access modifier explicit: <c>internal</c> on a top-level type,
/// <c>private</c> on a member, a nested type included (spec § 12).
/// </summary>
/// <remarks>
/// Interface members, enum members, static constructors, finalizers, operators and explicit
/// interface implementations have no access slot and are left alone.
/// </remarks>
public sealed class ExplicitAccessRewriter
    : CommentKeepingRewriter
{
    private static readonly SyntaxKind[] AccessKinds
        =
        [
            SyntaxKind.PublicKeyword,
            SyntaxKind.InternalKeyword,
            SyntaxKind.ProtectedKeyword,
            SyntaxKind.PrivateKeyword,
        ];

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
        => base.VisitClassDeclaration(
            WithExplicitAccess(
                ImplicitTypeAccess(node),
                node));

    public override SyntaxNode? VisitConstructorDeclaration(
        ConstructorDeclarationSyntax node)
        => HasStaticModifier(node.Modifiers)
        ? base.VisitConstructorDeclaration(node)
        : base.VisitConstructorDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

    private static bool HasStaticModifier(
        SyntaxTokenList modifiers)
        => modifiers.Any(
            t => t.IsKind(SyntaxKind.StaticKeyword));

    public override SyntaxNode? VisitConversionOperatorDeclaration(
        ConversionOperatorDeclarationSyntax node)
        => base.VisitConversionOperatorDeclaration(node); // operators have no access slot

    public override SyntaxNode? VisitDelegateDeclaration(
        DelegateDeclarationSyntax node)
        => WithExplicitAccess(
            ImplicitTypeAccess(node),
            node);

    public override SyntaxNode? VisitDestructorDeclaration(
        DestructorDeclarationSyntax node)
        => base.VisitDestructorDeclaration(node); // finalizers have no access slot

    public override SyntaxNode? VisitEnumDeclaration(
        EnumDeclarationSyntax node)
        => WithExplicitAccess(
            ImplicitTypeAccess(node),
            node); // enum members keep no access

    public override SyntaxNode? VisitEventDeclaration(
        EventDeclarationSyntax node)
        => HasExplicitInterfaceSpec(node)
        ? base.VisitEventDeclaration(node)
        : base.VisitEventDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

    public override SyntaxNode? VisitEventFieldDeclaration(
        EventFieldDeclarationSyntax node)
        => base.VisitEventFieldDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

    public override SyntaxNode? VisitFieldDeclaration(
        FieldDeclarationSyntax node)
        => base.VisitFieldDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

    public override SyntaxNode? VisitIndexerDeclaration(
        IndexerDeclarationSyntax node)
        => HasExplicitInterfaceSpec(node)
        ? base.VisitIndexerDeclaration(node)
        : base.VisitIndexerDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
        // Interface members keep their implicit public, so there is no descent.
        => WithExplicitAccess(
            ImplicitTypeAccess(node),
            node);

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
        => HasExplicitInterfaceSpec(node)
        ? base.VisitMethodDeclaration(node)
        : base.VisitMethodDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

    public override SyntaxNode? VisitOperatorDeclaration(
        OperatorDeclarationSyntax node)
        => base.VisitOperatorDeclaration(node); // operators must be public static — no slot

    public override SyntaxNode? VisitPropertyDeclaration(
        PropertyDeclarationSyntax node)
        => HasExplicitInterfaceSpec(node)
        ? base.VisitPropertyDeclaration(node)
        : base.VisitPropertyDeclaration(
            WithExplicitAccess(
                SyntaxKind.PrivateKeyword,
                node));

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

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
        => base.VisitRecordDeclaration(
            WithExplicitAccess(
                ImplicitTypeAccess(node),
                node));

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
        => base.VisitStructDeclaration(
            WithExplicitAccess(
                ImplicitTypeAccess(node),
                node));

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
        => base.VisitUnionDeclaration(
            WithExplicitAccess(
                ImplicitTypeAccess(node),
                node));

    private static T WithExplicitAccess<T>(
        SyntaxKind accessKind,
        T node)
        where T : MemberDeclarationSyntax
    {
        if (HasAccessModifier(node.Modifiers)
            || ForbidsExplicitAccess(node.Modifiers)
            || HasSwitchedOffAccess(node))
        {
            return node;
        }

        // The anchor's leading trivia (indent, blank lines, doc comment) moves to the new
        // keyword and must leave its old home, or it is duplicated.
        var anchorToken
            = FirstNonAttributeToken(node);

        var accessToken
            = SyntaxFactory.Token(accessKind)
                .WithLeadingTrivia(anchorToken.LeadingTrivia)
                .WithTrailingTrivia(SyntaxFactory.Space);

        node
            = node.ReplaceToken(
                anchorToken,
                anchorToken.WithLeadingTrivia());

        return (T)node.WithModifiers(
            node
                .Modifiers
                .Insert(
                    0,
                    accessToken));
    }

    private static bool HasAccessModifier(
        SyntaxTokenList modifiers)
        => modifiers.Any(
            t => AccessKinds.Contains(t.Kind()));

    // A `file` type cannot carry an access modifier (CS9052), and a `partial` type may
    // declare its access on a sibling in another file, which a file-by-file pass cannot
    // see (CS0262).
    private static bool ForbidsExplicitAccess(
        SyntaxTokenList modifiers)
        => modifiers.Any(
            t => t.IsKind(SyntaxKind.FileKeyword)
                || t.IsKind(SyntaxKind.PartialKeyword));

    // `#if X` / `public` / `#endif` / `static int F()`: with X on the member has its access
    // already (or is `file` or `partial`), and a second modifier would break it.
    private static bool HasSwitchedOffAccess(
        MemberDeclarationSyntax node)
        => node
            .Modifiers
            .Append(
                FirstNonAttributeToken(node))
            .Append(
                node
                    .Modifiers
                    .Count
                    == 0
                    ? default
                    : node
                        .Modifiers[^1]
                        .GetNextToken())
            .SelectMany(token => token.LeadingTrivia)
            .Where(
                trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia))
            .Any(
                trivia => EndsInModifiersWithAccess(trivia.ToString()));

    // Modifiers follow the attribute lists; anchoring on GetFirstToken() would move the
    // `[`'s leading trivia (the doc comment) past the attribute.
    private static SyntaxToken FirstNonAttributeToken(
        MemberDeclarationSyntax node)
        => node
            .AttributeLists
            .Count
        == 0
        ? node.GetFirstToken()
        : node
            .AttributeLists[^1]
            .GetLastToken()
            .GetNextToken();

    private static bool EndsInModifiersWithAccess(
        string disabledText)
        => SyntaxFactory.ParseTokens(disabledText)
            .Where(
                token => !token.IsKind(SyntaxKind.EndOfFileToken))
            .Reverse()
            .TakeWhile(
                token => token.Text is "partial" or "file"
                    || ModifierOrderRewriter.IsModifier(token.Kind()))
            .Any(
                token => AccessKinds.Contains(token.Kind())
                    || token.Text is "partial" or "file");

    // `internal` on a nested type would widen it, and a private type in one of its public
    // members would then no longer compile (CS0050 to CS0061).
    private static SyntaxKind ImplicitTypeAccess(
        MemberDeclarationSyntax type)
        => type.Parent is TypeDeclarationSyntax
        ? SyntaxKind.PrivateKeyword
        : SyntaxKind.InternalKeyword;
}
