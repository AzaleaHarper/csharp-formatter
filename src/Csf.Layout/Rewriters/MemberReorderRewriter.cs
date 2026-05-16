using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Reorders type members into the spec § 4.7 kind groups (const fields,
/// static-readonly fields, instance fields, constructors, finalizer, events,
/// properties, indexers, methods, operators, conversion operators, nested
/// types), alphabetical within each group; constructors by ascending arity.
/// The newspaper rule (§ 4.7 step 3) needs a SemanticModel and is deferred to
/// Plan 4. A type whose field/property initializer references a sibling member
/// is left untouched — reordering could change initialiser evaluation order.
/// </summary>
public sealed class MemberReorderRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node)
    {
        node = (ClassDeclarationSyntax)base.VisitClassDeclaration(node)!;
        return node.WithMembers(ReorderMembers(node.Members));
    }

    public override SyntaxNode? VisitInterfaceDeclaration(InterfaceDeclarationSyntax node)
    {
        node = (InterfaceDeclarationSyntax)base.VisitInterfaceDeclaration(node)!;
        return node.WithMembers(ReorderMembers(node.Members));
    }

    public override SyntaxNode? VisitRecordDeclaration(RecordDeclarationSyntax node)
    {
        node = (RecordDeclarationSyntax)base.VisitRecordDeclaration(node)!;
        return node.WithMembers(ReorderMembers(node.Members));
    }

    public override SyntaxNode? VisitStructDeclaration(StructDeclarationSyntax node)
    {
        node = (StructDeclarationSyntax)base.VisitStructDeclaration(node)!;
        return node.WithMembers(ReorderMembers(node.Members));
    }

    // Constructors sub-sort by parameter count; every other group ignores arity.
    private static int ArityOf(MemberDeclarationSyntax member)
        => member is ConstructorDeclarationSyntax constructor
            ? constructor.ParameterList.Parameters.Count
            : 0;

    private static int GroupOf(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field when HasModifier(field, SyntaxKind.ConstKeyword) => 1,
        FieldDeclarationSyntax field when IsStaticReadonly(field) => 2,
        FieldDeclarationSyntax => 3,
        ConstructorDeclarationSyntax => 4,
        DestructorDeclarationSyntax => 5,
        EventDeclarationSyntax or EventFieldDeclarationSyntax => 6,
        PropertyDeclarationSyntax => 7,
        IndexerDeclarationSyntax => 8,
        MethodDeclarationSyntax => 9,
        OperatorDeclarationSyntax => 10,
        ConversionOperatorDeclarationSyntax => 11,
        BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => 12,
        _ => 13,
    };

    private static bool HasCrossReferencingInitializer(SyntaxList<MemberDeclarationSyntax> members)
    {
        var siblingNames = new HashSet<string>(members.SelectMany(MemberNames), StringComparer.Ordinal);
        return members
            .SelectMany(InitializersOf)
            .SelectMany(initializer => initializer.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            .Any(identifier => siblingNames.Contains(identifier.Identifier.ValueText));
    }

    private static bool HasModifier(FieldDeclarationSyntax field, SyntaxKind modifier)
        => field.Modifiers.Any(token => token.IsKind(modifier));

    private static IEnumerable<ExpressionSyntax> InitializersOf(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Variables
            .Where(variable => variable.Initializer is not null)
            .Select(variable => variable.Initializer!.Value),
        PropertyDeclarationSyntax { Initializer: not null } property => [property.Initializer.Value],
        _ => [],
    };

    private static bool IsStaticReadonly(FieldDeclarationSyntax field)
        => HasModifier(field, SyntaxKind.StaticKeyword) && HasModifier(field, SyntaxKind.ReadOnlyKeyword);

    private static IEnumerable<string> MemberNames(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax field => field.Declaration.Variables.Select(v => v.Identifier.ValueText),
        EventFieldDeclarationSyntax e => e.Declaration.Variables.Select(v => v.Identifier.ValueText),
        EventDeclarationSyntax e => [e.Identifier.ValueText],
        PropertyDeclarationSyntax property => [property.Identifier.ValueText],
        MethodDeclarationSyntax method => [method.Identifier.ValueText],
        BaseTypeDeclarationSyntax type => [type.Identifier.ValueText],
        DelegateDeclarationSyntax @delegate => [@delegate.Identifier.ValueText],
        _ => [],
    };

    private static string NameKeyOf(MemberDeclarationSyntax member) => member switch
    {
        FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.ValueText ?? "",
        EventFieldDeclarationSyntax e => e.Declaration.Variables.FirstOrDefault()?.Identifier.ValueText ?? "",
        EventDeclarationSyntax e => e.Identifier.ValueText,
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        MethodDeclarationSyntax method => method.Identifier.ValueText,
        BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
        DelegateDeclarationSyntax @delegate => @delegate.Identifier.ValueText,
        OperatorDeclarationSyntax @operator => @operator.OperatorToken.ValueText,
        ConversionOperatorDeclarationSyntax conversion => conversion.Type.ToString(),
        _ => "",
    };

    private static SyntaxList<MemberDeclarationSyntax> ReorderMembers(
        SyntaxList<MemberDeclarationSyntax> members)
    {
        if (members.Count < 2) return members;
        if (HasCrossReferencingInitializer(members)) return members;

        // OrderBy is stable, so members tying on group/arity/name keep source order.
        return SyntaxFactory.List(members
            .OrderBy(GroupOf)
            .ThenBy(ArityOf)
            .ThenBy(NameKeyOf, StringComparer.Ordinal));
    }
}
