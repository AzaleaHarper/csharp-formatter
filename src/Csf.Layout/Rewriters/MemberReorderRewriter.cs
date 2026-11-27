using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Reorders type members into the spec § 4.7 "newspaper" kind groups, in order:
/// <list type="number">
///   <item>constants (<c>const</c> fields)</item>
///   <item>static fields (every <c>static</c> field, readonly or not)</item>
///   <item>instance fields</item>
///   <item>constructors — including a static constructor — by ascending arity</item>
///   <item>properties and indexers</item>
///   <item>events</item>
///   <item>methods — finalizers, operators and conversion operators sit here too</item>
///   <item>nested types</item>
/// </list>
/// Members are alphabetical within each group; constructors sub-sort by ascending
/// arity. The newspaper rule (§ 4.7 step 3) that interleaves private helpers
/// behind their callers needs a <see cref="SemanticModel"/> and lives in
/// <see cref="Semantic.NewspaperOrderRewriter"/>, which refines the methods group
/// after this pass. A type whose field/property initializer references a sibling
/// member is left untouched — reordering could change initialiser evaluation
/// order (static and instance field-initializer order is semantically
/// significant). Enum members are a positional contract and are never visited.
/// A C# 14 extension block sorts as a nameless nested type and its own members are
/// ordered within it. A C# 15 union's members are ordered like a struct's; its case
/// types are a positional list and stay as written.
/// </summary>
public sealed class MemberReorderRewriter
    : CSharpSyntaxRewriter
{
    // Constructors sub-sort by parameter count; every other group ignores arity.
    private static int ArityOf(
        MemberDeclarationSyntax member)
        => member is ConstructorDeclarationSyntax constructor
            ? constructor
                .ParameterList
                .Parameters
                .Count
            : 0;

    // The eight § 4.7 newspaper kind groups: constants, static fields, instance
    // fields, constructors, properties/indexers, events, methods, nested types.
    private static int GroupOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field when HasModifier(
                field,
                SyntaxKind.ConstKeyword) => 1,
            FieldDeclarationSyntax field when HasModifier(
                field,
                SyntaxKind.StaticKeyword) => 2,
            FieldDeclarationSyntax => 3,
            ConstructorDeclarationSyntax => 4,
            PropertyDeclarationSyntax
                or IndexerDeclarationSyntax => 5,
            EventDeclarationSyntax
                or EventFieldDeclarationSyntax => 6,
            MethodDeclarationSyntax
                or DestructorDeclarationSyntax
                or OperatorDeclarationSyntax
                or ConversionOperatorDeclarationSyntax => 7,
            BaseTypeDeclarationSyntax
                or DelegateDeclarationSyntax => 8,
            _ => 9,
        };

    private static bool HasModifier(
        FieldDeclarationSyntax field,
        SyntaxKind modifier)
        => field
            .Modifiers
            .Any(token => token.IsKind(modifier));

    private static bool HasCrossReferencingInitializer(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        HashSet<string> siblingNames
            = new(
                members
                    .SelectMany(
                        MemberNames),
                StringComparer.Ordinal);

        return members
            .SelectMany(
                InitializersOf)
            .SelectMany(
                initializer =>
                    initializer
                        .DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>())
            .Any(
                identifier =>
                    siblingNames
                        .Contains(
                            identifier
                                .Identifier
                                .ValueText));
    }

    private static IEnumerable<ExpressionSyntax> InitializersOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Where(variable => variable.Initializer is not null)
                    .Select(variable => variable.Initializer!.Value),
            PropertyDeclarationSyntax
            {
                Initializer: not null
            } property => [
                property
                    .Initializer
                    .Value
            ],
            _ => [],
        };

    private static IEnumerable<string> MemberNames(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax field =>
                field
                    .Declaration
                    .Variables
                    .Select(
                        v =>
                            v
                                .Identifier
                                .ValueText),
            EventFieldDeclarationSyntax e =>
                e
                    .Declaration
                    .Variables
                    .Select(
                        v =>
                            v
                                .Identifier
                                .ValueText),
            EventDeclarationSyntax e => [
                e
                    .Identifier
                    .ValueText
            ],
            PropertyDeclarationSyntax property => [
                property
                    .Identifier
                    .ValueText
            ],
            MethodDeclarationSyntax method => [
                method
                    .Identifier
                    .ValueText
            ],
            BaseTypeDeclarationSyntax type => [
                type
                    .Identifier
                    .ValueText
            ],
            DelegateDeclarationSyntax @delegate => [
                @delegate
                    .Identifier
                    .ValueText
            ],
            _ => [],
        };

    private static string NameKeyOf(
        MemberDeclarationSyntax member)
        => member switch
        {
            FieldDeclarationSyntax f =>
                f
                    .Declaration
                    .Variables
                    .FirstOrDefault()
                    ?.Identifier
                    .ValueText
                ?? "",
            EventFieldDeclarationSyntax e =>
                e
                    .Declaration
                    .Variables
                    .FirstOrDefault()
                    ?.Identifier
                    .ValueText
                ?? "",
            EventDeclarationSyntax e =>
                e
                    .Identifier
                    .ValueText,
            PropertyDeclarationSyntax property =>
                property
                    .Identifier
                    .ValueText,
            MethodDeclarationSyntax method =>
                method
                    .Identifier
                    .ValueText,
            BaseTypeDeclarationSyntax type =>
                type
                    .Identifier
                    .ValueText,
            DelegateDeclarationSyntax @delegate =>
                @delegate
                    .Identifier
                    .ValueText,
            OperatorDeclarationSyntax @operator =>
                @operator
                    .OperatorToken
                    .ValueText,
            ConversionOperatorDeclarationSyntax conversion =>
                conversion
                    .Type
                    .ToString(),
            _ => "",
        };

    private static SyntaxList<MemberDeclarationSyntax> ReorderMembers(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        if (members.Count < 2)
        {
            return members;
        }

        if (HasCrossReferencingInitializer(members))
        {
            return members;
        }

        if (PreprocessorTrivia.AnyMemberCarriesDirective(members))
        {
            // A `#region` / `#endregion` (or `#if`/`#endif`) pair lives in the
            // leading/trailing trivia of the members it brackets. Reordering would
            // separate the pair and orphan the directives; we leave the type alone.
            return members;
        }

        // OrderBy is stable, so members tying on group/arity/name keep source order.
        return SyntaxFactory
            .List(
                members
                    .OrderBy(
                        GroupOf)
                    .ThenBy(
                        ArityOf)
                    .ThenBy(
                        NameKeyOf,
                        StringComparer.Ordinal));
    }

    public override SyntaxNode? VisitClassDeclaration(
        ClassDeclarationSyntax node)
    {
        node
            = (ClassDeclarationSyntax)base
                .VisitClassDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    // Sorts within the block only: a member's receiver is its block, so it never crosses one.
    public override SyntaxNode? VisitExtensionBlockDeclaration(
        ExtensionBlockDeclarationSyntax node)
    {
        node
            = (ExtensionBlockDeclarationSyntax)base
                .VisitExtensionBlockDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitInterfaceDeclaration(
        InterfaceDeclarationSyntax node)
    {
        node
            = (InterfaceDeclarationSyntax)base
                .VisitInterfaceDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitRecordDeclaration(
        RecordDeclarationSyntax node)
    {
        node
            = (RecordDeclarationSyntax)base
                .VisitRecordDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitStructDeclaration(
        StructDeclarationSyntax node)
    {
        node
            = (StructDeclarationSyntax)base
                .VisitStructDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }

    public override SyntaxNode? VisitUnionDeclaration(
        UnionDeclarationSyntax node)
    {
        node
            = (UnionDeclarationSyntax)base
                .VisitUnionDeclaration(
                    node)!;

        return node
            .WithMembers(
                ReorderMembers(
                    node.Members));
    }
}
