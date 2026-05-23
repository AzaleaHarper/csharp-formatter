using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Enforces the <c>Async</c> suffix on non-public methods that return
/// <see cref="System.Threading.Tasks.Task"/> /
/// <see cref="System.Threading.Tasks.ValueTask"/> /
/// <see cref="System.Collections.Generic.IAsyncEnumerable{T}"/> (spec § 4.12).
/// The declaration and every in-file call site are renamed. Public methods are
/// <em>not</em> rewritten — renaming a public method is an API break — they are
/// recorded on <see cref="Warnings"/> instead.
/// </summary>
/// <remarks>
/// CORRECTNESS GUARDS. A method is renamed only when the rename is provably safe
/// within this file: it is non-public; it is not an <c>override</c>, not
/// <c>virtual</c>/<c>abstract</c>, and does not implement an interface member
/// (any of which would desynchronise the method from a contract its name is
/// bound to); its name does not already end in <c>Async</c>; and no other method
/// of the same name already carries the <c>Async</c> suffix in the same type
/// (a collision). The semantic model confirms the return type really is awaitable.
/// </remarks>
public sealed class AsyncSuffixRewriter
    : CSharpSyntaxRewriter,
    IWarningSource
{
    private const string AsyncSuffix
        = "Async";

    private DisabledTextGuard _disabledTextGuard
        = DisabledTextGuard.None;

    private readonly SemanticModel _model;

    private readonly Dictionary<IMethodSymbol, string> _renames
        = new(
            SymbolEqualityComparer.Default);

    private readonly List<string> _warnings
        = [];

    public AsyncSuffixRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    /// <summary>Public Task-returning methods that the spec says to warn about.</summary>
    public IReadOnlyList<string> Warnings
        => _warnings;

    private void ConsiderMethod(
        MethodDeclarationSyntax method)
    {
        if (_model
                .GetDeclaredSymbol(
                    method) is not IMethodSymbol symbol)
        {
            return;
        }

        if (!ReturnsAwaitable(
            symbol))
        {
            return;
        }

        if (symbol.Name.EndsWith(AsyncSuffix, StringComparison.Ordinal))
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
                        .ToLowerInvariant()} Task-returning method '{symbol
                        .Name}' should be suffixed 'Async' (not auto-rewritten — would break callers)");

            return;
        }

        if (!IsSafeToRename(
            symbol))
        {
            return;
        }

        if (_disabledTextGuard.MightReference(symbol.Name))
        {
            // A call site may be hidden in an inactive #if branch (see DisabledTextGuard).
            return;
        }

        _renames
            .Add(
                symbol,
                $"{symbol
                    .Name}{AsyncSuffix}");
    }

    private static bool ReturnsAwaitable(
        IMethodSymbol symbol)
    {
        var iTypeSymbol
            = symbol
                .ReturnType;

        if (iTypeSymbol.TypeKind == TypeKind.Error)
        {
            return false;
        }

        // Compare the type's metadata name + namespace directly rather than
        // allocating a fully-qualified display string per method.
        return IsAwaitableType(
            iTypeSymbol
                .OriginalDefinition);
    }

    private static bool IsAwaitableType(
        ITypeSymbol type)
        => type switch
        {

            {
                MetadataName: "Task"
                or "Task`1"
                or "ValueTask"
                or "ValueTask`1"
            } => IsNamespace(
                "System.Threading.Tasks",
                type),

            {
                MetadataName: "IAsyncEnumerable`1"
            } => IsNamespace(
                "System.Collections.Generic",
                type),
            _ => false,
        };

    private static bool IsNamespace(
        string expected,
        ITypeSymbol type)
    {
        var iNamespaceSymbol
            = type
                .ContainingNamespace;

        return iNamespaceSymbol is not null
            && !iNamespaceSymbol
                .IsGlobalNamespace
            && iNamespaceSymbol.ToDisplayString() == expected;
    }

    // Any method referenceable from another file — anything not `private`. The per-file
    // rewriter renames a declaration and its in-file call sites only, so renaming an
    // internal/protected/public method leaves cross-file callers dangling (CS1061). Only a
    // private method is provably file-local (partials excluded by IsSafeToRename).
    private static bool IsExternallyReferenceable(
        IMethodSymbol symbol)
        => symbol.DeclaredAccessibility != Accessibility.Private;

    /// <summary>
    /// Reports whether renaming the method cannot break a contract or collide.
    /// </summary>
    private static bool IsSafeToRename(
        IMethodSymbol symbol)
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
            // different files. The per-file rewriter sees only ONE fragment, so
            // it would rename the declaration but leave callers in other
            // fragments dangling (CS0103). Skip partial-type members until the
            // rename plan can coordinate across fragments.
            return false;
        }

        return !NameIsTaken(
            symbol);
    }

    private static bool ImplementsInterfaceMember(
        IMethodSymbol symbol)
    {
        var iNamedTypeSymbol
            = symbol
                .ContainingType;

        // Only an interface member of the SAME NAME can be implicitly implemented
        // by this method — pre-filtering on the cheap name check avoids the costly
        // FindImplementationForInterfaceMember call for unrelated members.
        foreach (INamedTypeSymbol @interface in iNamedTypeSymbol.AllInterfaces)
        {
            foreach (ISymbol interfaceMember in @interface.GetMembers(symbol.Name))
            {
                if (interfaceMember is IMethodSymbol interfaceMethod
                    && SymbolEqualityComparer.Default.Equals(iNamedTypeSymbol.FindImplementationForInterfaceMember(interfaceMethod), symbol))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool DeclaredInPartialType(
        IMethodSymbol symbol)
        => symbol
            .ContainingType is { } iNamedTypeSymbol
            && iNamedTypeSymbol.DeclaringSyntaxReferences.Length > 1;

    private static bool NameIsTaken(
        IMethodSymbol symbol)
    {
        var targetName
            = $"{symbol
                .Name}{AsyncSuffix}";

        return symbol.ContainingType.GetMembers(targetName).Length > 0;
    }

    private void PlanRenames(
        CompilationUnitSyntax compilationUnit)
    {
        _disabledTextGuard
            = DisabledTextGuard.ForNode(
                compilationUnit);

        foreach (MethodDeclarationSyntax method in compilationUnit.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            ConsiderMethod(
                method);
        }
    }

    // The new name for a simple-name reference — identifier or generic name — to a
    // renamed method, or null.
    //
    // OriginalDefinition: a call to a generic method binds to the CONSTRUCTED symbol
    // (type args inferred), not the declared definition _renames is keyed by — so a
    // generic method's declaration would rename while its call sites did not (CS0103).
    //
    // CandidateSymbols fallback: csf's per-file compilation can fail overload
    // resolution on a call whose surrounding context does not fully bind — e.g. a
    // nested lambda whose delegate type depends on other inferred types — leaving
    // Symbol null with the intended method still in CandidateSymbols (MediatR's
    // NextWrapper, CS0103/CS1662). The candidate identifies the method, so the
    // reference renames in step with its (renamed) declaration. Both are no-ops for an
    // ordinary fully-resolved, non-generic call.
    private string? RenameFor(
        SimpleNameSyntax node)
    {
        var symbolInfo
            = _model
                .GetSymbolInfo(
                    node);

        var referencedMethods
            = symbolInfo
                .Symbol is IMethodSymbol resolved
                ? new[]
                {
                    resolved
                }
                : symbolInfo
                    .CandidateSymbols
                    .OfType<IMethodSymbol>();

        foreach (var method in referencedMethods)
        {
            if (_renames.TryGetValue(method.OriginalDefinition, out string? newName))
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

        // A renamed generic method called with explicit type arguments — `Wrap<int>(x)`
        // — is a generic name, not an identifier name (the inferred form `Wrap(x)` is an
        // identifier name handled by VisitIdentifierName). Renaming only the identifier
        // token keeps the type-argument list intact.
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

        if (_model.GetDeclaredSymbol(node)is IMethodSymbol symbol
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
}
