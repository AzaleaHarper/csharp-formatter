using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Enforces an <c>Is</c>/<c>Has</c>/<c>Can</c>/<c>Should</c> prefix on non-public
/// <see cref="bool"/> members — fields, properties and parameterless methods
/// (spec § 4.12). The declaration and every in-file reference are renamed.
/// Public members are not rewritten (renaming a public member is an API break);
/// they are recorded on <see cref="MemberRenameRewriter.Warnings"/> instead.
/// </summary>
/// <remarks>
/// CORRECTNESS GUARDS. A member is renamed only when provably safe within this file: it
/// is non-public; it does not already start with one of the four prefixes; the prefixed
/// name is not already taken in the same type; and
/// <see cref="MemberRenameRewriter.RenameWouldDesynchronize"/> clears it (not an
/// override / interface implementation / partial-type member). The new name preserves a
/// private field's leading underscore (<c>_ready</c> → <c>_isReady</c>).
/// </remarks>
public sealed class BoolPrefixRewriter
    : MemberRenameRewriter
{
    private static readonly string[] BoolPrefixes =
    [
        "Can",
        "Has",
        "Is",
        """Should"""
    ];

    public BoolPrefixRewriter(
        SemanticModel model)
        : base(
            model) { }

    protected override void PlanRenames(
        CompilationUnitSyntax compilationUnit)
    {
        // A single tree traversal — the tree is materialized once, not walked three
        // times. The three member kinds (property / parameterless method / field
        // declarator) are dispatched in kind order so the public-bool Warnings list keeps
        // its properties-then-methods-then-fields ordering (a diagnostic side-channel —
        // output is unaffected either way).
        var nodes
            = compilationUnit
                .DescendantNodes()
                .ToList();

        foreach (PropertyDeclarationSyntax property in nodes.OfType<PropertyDeclarationSyntax>())
        {
            ConsiderDeclarationNode(
                property);
        }

        foreach (MethodDeclarationSyntax method in nodes.OfType<MethodDeclarationSyntax>())
        {
            ConsiderDeclarationNode(
                method);
        }

        foreach (FieldDeclarationSyntax field in nodes.OfType<FieldDeclarationSyntax>())
        {
            ConsiderDeclarationNode(
                field);
        }
    }

    private void ConsiderDeclarationNode(
        SyntaxNode node)
    {
        if (node is PropertyDeclarationSyntax property)
        {
            ConsiderSymbol(
                Model
                    .GetDeclaredSymbol(
                        property));

            return;
        }

        if (node is MethodDeclarationSyntax
            {
                ParameterList.Parameters.Count: 0
            } method)
        {
            if (Model
                    .GetDeclaredSymbol(
                        method) is not IMethodSymbol methodSymbol)
            {
                return;
            }

            if (IsProgramEntryPoint(methodSymbol))
            {
                return;
            }

            ConsiderSymbol(
                methodSymbol);

            return;
        }

        if (node is not FieldDeclarationSyntax field)
        {
            return;
        }

        ConsiderFieldDeclarators(
            field);
    }

    private void ConsiderSymbol(
        ISymbol? symbol)
    {
        if (symbol is null)
        {
            return;
        }

        if (!IsBoolean(
            MemberType(
                symbol)))
        {
            return;
        }

        if (HasBoolPrefix(symbol.Name))
        {
            return;
        }

        if (IsExternallyReferenceable(symbol))
        {
            Warn(
                $"{symbol
                    .DeclaredAccessibility
                    .ToString()
                    .ToLowerInvariant()} bool member '{symbol
                    .Name}' should be Is/Has/Can/Should-prefixed (not auto-rewritten — would break callers)");

            return;
        }

        if (!IsSafeToRename(
            symbol))
        {
            return;
        }

        if (MightAppearInDisabledText(symbol.Name))
        {
            // A reference may be hidden in an inactive #if branch (see DisabledTextGuard).
            return;
        }

        Renames
            .Add(
                symbol,
                PrefixedName(
                    symbol
                        .Name));
    }

    private static bool IsBoolean(
        ITypeSymbol? type)
        => type is not null
            && type.SpecialType == SpecialType.System_Boolean;

    private static ITypeSymbol? MemberType(
        ISymbol symbol)
        => symbol switch
        {
            IPropertySymbol property =>
                property
                    .Type,
            IFieldSymbol field =>
                field
                    .Type,
            IMethodSymbol method =>
                method
                    .ReturnType,
            _ => null,
        };

    private static bool HasBoolPrefix(
        string name)
    {
        var bareName
            = name
                .StartsWith(
                    '_')
                ? name[1..]
                : name;

        return BoolPrefixes
            .Any(prefix => StartsWithPrefixWord(bareName, prefix));
    }

    // A prefix only counts when it is a whole leading word — `Issuer` is not `Is`-prefixed.
    // The next character must start a new word (upper, digit, end).
    private static bool StartsWithPrefixWord(
        string name,
        string prefix)
    {
        if (!name
            .StartsWith(
                prefix,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (name.Length == prefix.Length)
        {
            return true;
        }

        var next
            = name[prefix.Length];

        return char.IsUpper(next) || char.IsDigit(next);
    }

    private static bool IsSafeToRename(
        ISymbol symbol)
        => !RenameWouldDesynchronize(
            symbol)
            && symbol.ContainingType?.GetMembers(PrefixedName(symbol.Name)).Length == 0;

    /// <summary>
    /// Builds the prefixed name, preserving a leading underscore so a private field stays
    /// <c>_camelCase</c> (<c>_ready</c> → <c>_isReady</c>).
    /// </summary>
    private static string PrefixedName(
        string currentName)
    {
        if (currentName.StartsWith('_'))
        {
            return "_is" + IdentifierNaming.ToPascalCase(currentName[1..]);
        }

        return "Is" + IdentifierNaming.ToPascalCase(currentName);
    }

    private void ConsiderFieldDeclarators(
        FieldDeclarationSyntax field)
    {
        foreach (VariableDeclaratorSyntax declarator in field.Declaration.Variables)
        {
            ConsiderSymbol(
                Model
                    .GetDeclaredSymbol(
                        declarator));
        }
    }

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        var methodDeclarationSyntax
            = (MethodDeclarationSyntax)base
                .VisitMethodDeclaration(
                    node)!;

        return methodDeclarationSyntax
            .WithIdentifier(
                RenamedDeclaration(
                    Model
                        .GetDeclaredSymbol(
                            node),
                    methodDeclarationSyntax
                        .Identifier));
    }

    public override SyntaxNode? VisitPropertyDeclaration(
        PropertyDeclarationSyntax node)
    {
        var propertyDeclarationSyntax
            = (PropertyDeclarationSyntax)base
                .VisitPropertyDeclaration(
                    node)!;

        return propertyDeclarationSyntax
            .WithIdentifier(
                RenamedDeclaration(
                    Model
                        .GetDeclaredSymbol(
                            node),
                    propertyDeclarationSyntax
                        .Identifier));
    }

    public override SyntaxNode? VisitVariableDeclarator(
        VariableDeclaratorSyntax node)
    {
        var variableDeclaratorSyntax
            = (VariableDeclaratorSyntax)base
                .VisitVariableDeclarator(
                    node)!;

        // Only a field's declarator is a renamable member; a local variable's is not.
        if (node
                .Parent?.Parent is not FieldDeclarationSyntax)
        {
            return variableDeclaratorSyntax;
        }

        return variableDeclaratorSyntax
            .WithIdentifier(
                RenamedDeclaration(
                    Model
                        .GetDeclaredSymbol(
                            node),
                    variableDeclaratorSyntax
                        .Identifier));
    }
}
