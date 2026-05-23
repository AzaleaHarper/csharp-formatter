using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Enforces an <c>Is</c>/<c>Has</c>/<c>Can</c>/<c>Should</c> prefix on non-public
/// <see cref="bool"/> members — fields, properties and parameterless methods
/// (spec § 4.12). The declaration and every in-file reference are renamed.
/// Public members are not rewritten (renaming a public member is an API break);
/// they are recorded on <see cref="Warnings"/> instead.
/// </summary>
/// <remarks>
/// CORRECTNESS GUARDS. A member is renamed only when provably safe within this
/// file: it is non-public; it is not an <c>override</c>, <c>virtual</c> or
/// <c>abstract</c> member, and does not implement an interface member; it does
/// not already start with one of the four prefixes; and the prefixed name is not
/// already taken in the same type. The new name preserves a private field's
/// leading underscore (<c>_ready</c> → <c>_isReady</c>).
/// </remarks>
public sealed class BoolPrefixRewriter
    : CSharpSyntaxRewriter,
    IWarningSource
{
    private static readonly string[] BoolPrefixes =
    [
        "Can",
        "Has",
        "Is",
        """Should"""
    ];

    private DisabledTextGuard _disabledTextGuard
        = DisabledTextGuard.None;

    private readonly SemanticModel _model;

    private readonly Dictionary<ISymbol, string> _renames
        = new(
            SymbolEqualityComparer.Default);

    private readonly List<string> _warnings
        = [];

    public BoolPrefixRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    /// <summary>Public bool members that the spec says to warn about.</summary>
    public IReadOnlyList<string> Warnings
        => _warnings;

    private void ConsiderDeclarationNode(
        SyntaxNode node)
    {
        if (node is PropertyDeclarationSyntax property)
        {
            ConsiderSymbol(
                _model
                    .GetDeclaredSymbol(
                        property));

            return;
        }

        if (node is MethodDeclarationSyntax
            {
                ParameterList.Parameters.Count: 0
            } method)
        {
            ConsiderSymbol(
                _model
                    .GetDeclaredSymbol(
                        method));

            return;
        }

        if (!(node is FieldDeclarationSyntax field))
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
            _warnings
                .Add(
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

        if (_disabledTextGuard.MightReference(symbol.Name))
        {
            // A reference may be hidden in an inactive #if branch (see DisabledTextGuard).
            return;
        }

        _renames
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

    // A prefix only counts when it is a whole leading word — `Issuer` is not
    // `Is`-prefixed. The next character must start a new word (upper, digit, end).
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

    // Any member that can be referenced from ANOTHER file — anything not `private`. The
    // per-file rewriter renames a declaration and its in-file references only, so renaming
    // an internal/protected/public member (whose callers may be in other files of the same
    // assembly, or in derived types) leaves those callers dangling (CS1061 / CS0117). Only
    // a private member is provably file-local (the partial-type case is excluded by
    // IsSafeToRename). Externally-referenceable members are warned about, not renamed.
    private static bool IsExternallyReferenceable(
        ISymbol symbol)
        => symbol.DeclaredAccessibility != Accessibility.Private;

    private static bool IsSafeToRename(
        ISymbol symbol)
    {
        if (symbol.IsOverride
            || symbol.IsVirtual
            || symbol.IsAbstract)
        {
            return false;
        }

        if (ImplementsInterfaceMember(symbol))
        {
            return false;
        }

        if (DeclaredInPartialType(symbol))
        {
            // A partial-class member's declaration and its callers may live in
            // different files. The per-file rewriter only sees ONE fragment at
            // a time, so it renames the declaration in fragment A but leaves the
            // callers in fragment B unrenamed → CS0103. Until the rewriter can
            // coordinate across fragments, skip partial-type members.
            return false;
        }

        return symbol.ContainingType?.GetMembers(PrefixedName(symbol.Name)).Length == 0;
    }

    private static bool ImplementsInterfaceMember(
        ISymbol symbol)
    {
        var iNamedTypeSymbol
            = symbol
                .ContainingType;

        // Only an interface member of the SAME NAME can be implicitly implemented
        // by this member — pre-filtering on the cheap name check avoids the costly
        // FindImplementationForInterfaceMember call for unrelated members.
        foreach (INamedTypeSymbol @interface in iNamedTypeSymbol.AllInterfaces)
        {
            foreach (ISymbol interfaceMember in @interface.GetMembers(symbol.Name))
            {
                if (SymbolEqualityComparer.Default.Equals(iNamedTypeSymbol.FindImplementationForInterfaceMember(interfaceMember), symbol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool DeclaredInPartialType(
        ISymbol symbol)
        => symbol
            .ContainingType is { } iNamedTypeSymbol
            && iNamedTypeSymbol.DeclaringSyntaxReferences.Length > 1;

    /// <summary>
    /// Builds the prefixed name, preserving a leading underscore so a private
    /// field stays <c>_camelCase</c> (<c>_ready</c> → <c>_isReady</c>).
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
                _model
                    .GetDeclaredSymbol(
                        declarator));
        }
    }

    private void PlanRenames(
        CompilationUnitSyntax compilationUnit)
    {
        // A single tree traversal — the tree is materialized once, not walked
        // three times. The three member kinds (property / parameterless method /
        // field declarator) are then dispatched in kind order so the public-bool
        // Warnings list keeps its original properties-then-methods-then-fields
        // ordering (a diagnostic side-channel — output is unaffected either way).
        _disabledTextGuard
            = DisabledTextGuard.ForNode(
                compilationUnit);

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

    // The new name for a simple-name reference — identifier or generic name — to a
    // renamed member, or null. OriginalDefinition matches a constructed generic method
    // to its declaration; the CandidateSymbols fallback catches a reference whose
    // overload resolution failed because its surrounding context did not fully bind
    // (same gap as AsyncSuffixRewriter). Both are no-ops for an ordinary fully-resolved
    // reference — a field or property is its own original definition with no candidates.
    private string? RenameFor(
        SimpleNameSyntax node)
    {
        var symbolInfo
            = _model
                .GetSymbolInfo(
                    node);

        IEnumerable<ISymbol> referencedSymbols
            = symbolInfo
                .Symbol is { } resolved
                ? new[]
                {
                    resolved
                }
                : symbolInfo
                    .CandidateSymbols;

        foreach (var symbol in referencedSymbols)
        {
            if (_renames.TryGetValue(symbol.OriginalDefinition, out string? newName))
            {
                return newName;
            }
        }

        return null;
    }

    private static SyntaxToken RenamedToken(
        string newName,
        SyntaxToken original)
        => SyntaxFactory
            .Identifier(
                newName)
            .WithLeadingTrivia(
                original
                    .LeadingTrivia)
            .WithTrailingTrivia(
                original
                    .TrailingTrivia);

    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (node is CompilationUnitSyntax compilationUnit)
        {
            PlanRenames(
                compilationUnit);

            // Fast path: with nothing to rename, skip the whole traversal — the
            // per-identifier GetSymbolInfo lookups would be pure overhead.
            if (_renames.Count == 0)
            {
                return node;
            }
        }

        return base
            .Visit(
                node);
    }

    public override SyntaxNode? VisitGenericName(
        GenericNameSyntax node)
    {
        var genericNameSyntax
            = (GenericNameSyntax)base
                .VisitGenericName(
                    node)!;

        // A renamed generic method called with explicit type arguments —
        // `Ready<int>()` — is a generic name, not an identifier name. Renaming only the
        // identifier token keeps the type-argument list intact.
        if (RenameFor(
                node) is { } newName)
        {
            return genericNameSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        genericNameSyntax
                            .Identifier));
        }

        return genericNameSyntax;
    }

    public override SyntaxNode? VisitIdentifierName(
        IdentifierNameSyntax node)
    {
        var identifierNameSyntax
            = (IdentifierNameSyntax)base
                .VisitIdentifierName(
                    node)!;

        if (RenameFor(
                node) is { } newName)
        {
            return identifierNameSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        identifierNameSyntax
                            .Identifier));
        }

        return identifierNameSyntax;
    }

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        var methodDeclarationSyntax
            = (MethodDeclarationSyntax)base
                .VisitMethodDeclaration(
                    node)!;

        if (_model.GetDeclaredSymbol(node)is { } symbol
            && _renames.TryGetValue(symbol, out string? newName))
        {
            return methodDeclarationSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        methodDeclarationSyntax
                            .Identifier));
        }

        return methodDeclarationSyntax;
    }

    public override SyntaxNode? VisitPropertyDeclaration(
        PropertyDeclarationSyntax node)
    {
        var propertyDeclarationSyntax
            = (PropertyDeclarationSyntax)base
                .VisitPropertyDeclaration(
                    node)!;

        if (_model.GetDeclaredSymbol(node)is { } symbol
            && _renames.TryGetValue(symbol, out string? newName))
        {
            return propertyDeclarationSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        propertyDeclarationSyntax
                            .Identifier));
        }

        return propertyDeclarationSyntax;
    }

    public override SyntaxNode? VisitVariableDeclarator(
        VariableDeclaratorSyntax node)
    {
        var variableDeclaratorSyntax
            = (VariableDeclaratorSyntax)base
                .VisitVariableDeclarator(
                    node)!;

        if (node.Parent?.Parent is FieldDeclarationSyntax
            && _model.GetDeclaredSymbol(node)is { } symbol
            && _renames.TryGetValue(symbol, out string? newName))
        {
            return variableDeclaratorSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        variableDeclaratorSyntax
                            .Identifier));
        }

        return variableDeclaratorSyntax;
    }
}
