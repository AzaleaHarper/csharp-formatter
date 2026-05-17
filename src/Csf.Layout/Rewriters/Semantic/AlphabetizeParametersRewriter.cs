using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Alphabetises parameter declarations on methods and constructors — public API
/// included (spec § 4.12). Reordering a public method's parameters is a documented
/// breaking change for direct positional callers; the maintainer accepts that cost.
/// Universal exceptions are honoured: a <c>this</c> extension parameter stays first;
/// <c>CancellationToken</c> sorts last among normal parameters; optional
/// (default-valued) parameters and a <c>params</c> array stay at the tail.
/// </summary>
/// <remarks>
/// <para>
/// CORRECTNESS GUARD: some signatures must never be reordered because doing so
/// produces <em>uncompilable</em> code, not merely a breaking change:
/// </para>
/// <list type="bullet">
/// <item>an <c>override</c> method — its base member fixes the parameter order;</item>
/// <item>a <c>virtual</c> or <c>abstract</c> method — a derived <c>override</c>
/// elsewhere would mismatch;</item>
/// <item>a <c>partial</c> method — the other part's signature must match;</item>
/// <item>an explicit interface implementation (<c>void IFoo.Bar()</c>) — the
/// interfaces member fixes the order;</item>
/// <item>an implicit interface implementation — a method that satisfies an interface
/// member declared by a base interface of the containing type; the interface
/// member fixes the order.</item>
/// </list>
/// <para>
/// The implicit-interface case is why this is a <em>semantic</em> rewriter: it needs
/// the <see cref="SemanticModel"/> to resolve the method symbol and walk the
/// containing type's interfaces — see <see cref="ImplementsInterfaceMember"/>.
/// </para>
/// <para>
/// A regular (non-primary) constructor is never an override or interface
/// implementation, so every regular constructor is reorderable. A record's
/// <em>primary</em> constructor is left alone: its parameters are the record's
/// positional contract (deconstruction, <c>with</c>, positional patterns).
/// </para>
/// </remarks>
public sealed class AlphabetizeParametersRewriter : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public AlphabetizeParametersRewriter(SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
    }

    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        ConstructorDeclarationSyntax constructorDeclaration =
            (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;

        // A regular constructor is never an override or interface implementation, so
        // it is always reorderable. (A record primary constructor is a separate
        // syntax node — ParameterListSyntax on the record — and is not visited here.)
        return constructorDeclaration.WithParameterList(
            SortParameters(constructorDeclaration.ParameterList));
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        MethodDeclarationSyntax methodDeclaration =
            (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;

        if (MustNotReorder(node))
        {
            return methodDeclaration;
        }

        return methodDeclaration.WithParameterList(
            SortParameters(methodDeclaration.ParameterList));
    }

    // Sort group, in declaration order: this-extension (0), normal (1),
    // CancellationToken (2 — last among normals), optional (3), params (4).
    private static int GroupOf(ParameterSyntax parameter)
    {
        if (parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.ThisKeyword))) return 0;
        if (parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.ParamsKeyword))) return 4;
        if (parameter.Default is not null) return 3;
        if (IsCancellationToken(parameter)) return 2;
        return 1;
    }

    private static bool HasUnreorderableModifier(SyntaxTokenList modifiers) =>
        modifiers.Any(m =>
            m.IsKind(SyntaxKind.OverrideKeyword)
            || m.IsKind(SyntaxKind.VirtualKeyword)
            || m.IsKind(SyntaxKind.AbstractKeyword)
            || m.IsKind(SyntaxKind.PartialKeyword));

    /// <summary>
    /// Reports whether this method satisfies an interface member — explicitly or
    /// implicitly — declared by an interface the containing type implements.
    /// </summary>
    /// <remarks>
    /// The public Roslyn API exposes no single "all interface implementations"
    /// property, so the check is done structurally: for every member of every
    /// interface in the containing type's <see cref="ITypeSymbol.AllInterfaces"/>,
    /// ask the type which member implements it via
    /// <see cref="ITypeSymbol.FindImplementationForInterfaceMember"/> and compare it
    /// to this method's symbol. A match means the interface member fixes the
    /// parameter order, so the method must not be reordered.
    /// </remarks>
    private bool ImplementsInterfaceMember(MethodDeclarationSyntax methodDeclaration)
    {
        IMethodSymbol? methodSymbol = _model.GetDeclaredSymbol(methodDeclaration);
        if (methodSymbol is null)
        {
            return false;
        }

        INamedTypeSymbol containingType = methodSymbol.ContainingType;
        return containingType.AllInterfaces
            .SelectMany(interfaceType => interfaceType.GetMembers())
            .Select(containingType.FindImplementationForInterfaceMember)
            .Any(implementation =>
                SymbolEqualityComparer.Default.Equals(implementation, methodSymbol));
    }

    private static bool IsCancellationToken(ParameterSyntax parameter)
    {
        string type = parameter.Type?.ToString() ?? string.Empty;
        return type == "CancellationToken"
            || type.EndsWith(".CancellationToken", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports whether reordering this method's parameters would break compilation —
    /// the method is an override / virtual / abstract / partial declaration, an
    /// explicit interface implementation, or an implicit interface implementation.
    /// </summary>
    private bool MustNotReorder(MethodDeclarationSyntax methodDeclaration) =>
        HasUnreorderableModifier(methodDeclaration.Modifiers)
        || methodDeclaration.ExplicitInterfaceSpecifier is not null
        || ImplementsInterfaceMember(methodDeclaration);

    private static ParameterListSyntax SortParameters(ParameterListSyntax parameterList)
    {
        SeparatedSyntaxList<ParameterSyntax> parameters = parameterList.Parameters;
        if (parameters.Count < 2) return parameterList;

        ParameterSyntax[] sorted = parameters
            .OrderBy(GroupOf)
            .ThenBy(parameter => parameter.Identifier.ValueText, StringComparer.Ordinal)
            .ToArray();

        // Keep every separator (and its trivia) at its original slot; swap only
        // the parameter nodes. Even slots are nodes, odd slots are separators.
        SyntaxNodeOrTokenList withSeparators = parameters.GetWithSeparators();
        var rebuilt = new List<SyntaxNodeOrToken>(withSeparators.Count);
        for (int slot = 0; slot < withSeparators.Count; slot++)
        {
            rebuilt.Add(slot % 2 == 0 ? sorted[slot / 2] : withSeparators[slot]);
        }
        return parameterList.WithParameters(SyntaxFactory.SeparatedList<ParameterSyntax>(rebuilt));
    }
}
