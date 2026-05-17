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
/// CONSISTENT "SIGNATURE FAMILY" REORDERING. Some methods do not stand alone: an
/// interface member and all its implementations, a <c>virtual</c>/<c>abstract</c>
/// method and all its <c>override</c>s, and the two halves of a <c>partial</c>
/// method all share one signature. Sorting any member of such a family
/// <em>independently</em> would diverge from the rest of the family (the parameter
/// <em>names</em> differ between, say, an interface member and its implementer, so
/// an alphabetical sort lands on a different order) and produce uncompilable code
/// (CS0535 / CS0539).
/// </para>
/// <para>
/// The fix is to pick one canonical member — the <em>family root</em> — and apply
/// the <em>same</em> permutation derived from the root to every member:
/// </para>
/// <list type="bullet">
/// <item>for an interface member, or any method that implements one (directly, or
/// transitively through a <c>virtual</c>/<c>override</c> chain), the root is the
/// interface member;</item>
/// <item>for a <c>virtual</c>/<c>abstract</c> method that implements no interface
/// member, or any <c>override</c> of it, the root is the topmost member of the
/// <see cref="IMethodSymbol.OverriddenMethod"/> chain;</item>
/// <item>for a <c>partial</c> method, either part is the root (both parts have the
/// same parameter names, so the permutation is identical whichever is chosen);</item>
/// <item>a standalone method — not an override, not virtual/abstract, not an
/// interface member or implementation — is its own root.</item>
/// </list>
/// <para>
/// The permutation is only applied when the root is <em>in source</em> — its symbol
/// has a source <see cref="Location"/>, meaning the root declaration is part of the
/// compilation's file set and we own it. When the root lives only in metadata
/// (e.g. an <c>override</c> of <see cref="object.Equals(object)"/>), the method is
/// skipped: we cannot reorder a signature we do not own.
/// </para>
/// <para>
/// Resolving the root needs a <see cref="SemanticModel"/> — hence a <em>semantic</em>
/// rewriter. The model's <see cref="Compilation"/> holds the whole file set, so the
/// root of a family whose declarations span several files still resolves to a source
/// symbol.
/// </para>
/// <para>
/// A regular (non-primary) constructor is never an override or interface
/// implementation, so every regular constructor is reordered by its own parameters.
/// A record's <em>primary</em> constructor is left alone: its parameters are the
/// record's positional contract (deconstruction, <c>with</c>, positional patterns) —
/// but it is a separate syntax node and is not visited here anyway.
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
        // it is always its own family root and reordered by its own parameters.
        // (A record primary constructor is a separate syntax node — ParameterListSyntax
        // on the record — and is not visited here.)
        return constructorDeclaration.WithParameterList(
            SortParameters(constructorDeclaration.ParameterList));
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        MethodDeclarationSyntax methodDeclaration =
            (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;

        IMethodSymbol? methodSymbol = _model.GetDeclaredSymbol(node);
        if (methodSymbol is null)
        {
            // No symbol — fall back to a self-reorder; cannot be worse than today.
            return methodDeclaration.WithParameterList(
                SortParameters(methodDeclaration.ParameterList));
        }

        IMethodSymbol familyRoot = FamilyRootOf(methodSymbol);
        if (!IsInSource(familyRoot))
        {
            // The root lives only in metadata — we cannot reorder what we do not own.
            return methodDeclaration;
        }

        return methodDeclaration.WithParameterList(
            ApplyPermutation(methodDeclaration.ParameterList, PermutationOf(familyRoot)));
    }

    /// <summary>
    /// Reorders <paramref name="parameterList"/> by the given permutation —
    /// <c>permutation[oldIndex]</c> is the slot the parameter at <paramref name="oldIndex"/>
    /// moves to — keeping every separator (and its trivia) in its original slot.
    /// </summary>
    private static ParameterListSyntax ApplyPermutation(
        ParameterListSyntax parameterList,
        int[] permutation)
    {
        SeparatedSyntaxList<ParameterSyntax> parameters = parameterList.Parameters;
        if (parameters.Count < 2 || permutation.Length != parameters.Count)
        {
            return parameterList;
        }

        var sorted = new ParameterSyntax[parameters.Count];
        for (int oldIndex = 0; oldIndex < parameters.Count; oldIndex++)
        {
            sorted[permutation[oldIndex]] = parameters[oldIndex];
        }

        return parameterList.WithParameters(RebuildKeepingSeparators(parameters, sorted));
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of <paramref name="methodSymbol"/> — the
    /// canonical member whose parameter order the whole signature family follows.
    /// </summary>
    /// <remarks>
    /// A single pass is not enough. A <c>virtual</c> method can <em>both</em> implement
    /// an interface member <em>and</em> be overridden in a derived class. For such an
    /// <c>override</c>, <see cref="InterfaceMemberOf"/> finds nothing — Roslyn's
    /// <see cref="ITypeSymbol.FindImplementationForInterfaceMember"/> resolves the
    /// interface to the original <c>virtual</c> declaration, never to an override —
    /// while <see cref="TopmostOverridden"/> only reaches the <c>virtual</c> base and
    /// never crosses into the interface. The override would root on the virtual base
    /// while the base roots on the interface member: divergent roots, divergent
    /// permutations, uncompilable code (CS0115).
    /// <para>
    /// The fix is to apply both lifts — <see cref="TopmostOverridden"/> and
    /// <see cref="InterfaceMemberOf"/> — repeatedly until the result stops changing.
    /// Each lift only ever moves toward the same true root, so the iteration count is
    /// bounded by the family's chain depth; it is additionally capped by tracking
    /// visited symbols to rule out any infinite loop.
    /// </para>
    /// </remarks>
    private static IMethodSymbol FamilyRootOf(IMethodSymbol methodSymbol)
    {
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        IMethodSymbol root = methodSymbol;
        while (visited.Add(root))
        {
            IMethodSymbol lifted = InterfaceMemberOf(TopmostOverridden(root));
            if (SymbolEqualityComparer.Default.Equals(lifted, root))
            {
                return root;
            }
            root = lifted;
        }
        return root;
    }

    // Sort group, in declaration order: this-extension (0), normal (1),
    // CancellationToken (2 — last among normals), optional (3), params (4).
    // The extension receiver is not flagged on the IParameterSymbol itself; it is
    // always parameter 0 of an IMethodSymbol whose IsExtensionMethod is set, so the
    // caller passes isExtensionReceiver explicitly.
    private static int GroupOf(IParameterSymbol parameter, bool isExtensionReceiver)
    {
        if (isExtensionReceiver) return 0;
        if (parameter.IsParams) return 4;
        if (parameter.IsOptional || parameter.HasExplicitDefaultValue) return 3;
        if (IsCancellationToken(parameter)) return 2;
        return 1;
    }

    private static int GroupOf(ParameterSyntax parameter)
    {
        if (parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.ThisKeyword))) return 0;
        if (parameter.Modifiers.Any(m => m.IsKind(SyntaxKind.ParamsKeyword))) return 4;
        if (parameter.Default is not null) return 3;
        if (IsCancellationToken(parameter)) return 2;
        return 1;
    }

    /// <summary>
    /// Finds the interface member <paramref name="methodSymbol"/> implements — explicitly
    /// or implicitly, including an implicit implementation inherited through a base class —
    /// or returns <paramref name="methodSymbol"/> itself when it implements none.
    /// </summary>
    /// <remarks>
    /// The public Roslyn API exposes no single "all interface implementations" property,
    /// so the check is structural: for every member of every interface in the containing
    /// type's <see cref="ITypeSymbol.AllInterfaces"/>, ask the type which member
    /// implements it via <see cref="ITypeSymbol.FindImplementationForInterfaceMember"/>
    /// and compare. Walking the base-type chain catches an implicit implementation
    /// inherited from a base class.
    /// </remarks>
    private static IMethodSymbol InterfaceMemberOf(IMethodSymbol methodSymbol)
    {
        // An interface member itself is the root of its own family.
        if (methodSymbol.ContainingType.TypeKind == TypeKind.Interface)
        {
            return methodSymbol;
        }

        for (INamedTypeSymbol? type = methodSymbol.ContainingType;
            type is not null;
            type = type.BaseType)
        {
            IMethodSymbol? interfaceMember = InterfaceMemberImplementedBy(methodSymbol, type);
            if (interfaceMember is not null)
            {
                return interfaceMember;
            }
        }

        return methodSymbol;
    }

    /// <summary>
    /// Returns the interface member that <paramref name="methodSymbol"/> implements when
    /// <paramref name="implementingType"/> is asked to resolve its interface members —
    /// or <c>null</c> when it implements none through that type.
    /// </summary>
    private static IMethodSymbol? InterfaceMemberImplementedBy(
        IMethodSymbol methodSymbol,
        INamedTypeSymbol implementingType)
        => implementingType.AllInterfaces
            .SelectMany(interfaceType => interfaceType.GetMembers().OfType<IMethodSymbol>())
            .FirstOrDefault(interfaceMethod => SymbolEqualityComparer.Default.Equals(
                implementingType.FindImplementationForInterfaceMember(interfaceMethod),
                methodSymbol));

    // The file-set compilation has no project references, so a type may fail to bind
    // and arrive as an IErrorTypeSymbol. Match on the simple name only — exactly as the
    // syntax-based check does — so an unresolved CancellationToken still sorts last.
    private static bool IsCancellationToken(IParameterSymbol parameter)
        => parameter.Type.Name == "CancellationToken";

    private static bool IsCancellationToken(ParameterSyntax parameter)
    {
        string type = parameter.Type?.ToString() ?? string.Empty;
        return type == "CancellationToken"
            || type.EndsWith(".CancellationToken", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports whether <paramref name="methodSymbol"/> is declared in the compilation's
    /// file set — its symbol has a source <see cref="Location"/>. A metadata-only symbol
    /// (e.g. <see cref="object.Equals(object)"/>) is not in source and cannot be reordered.
    /// </summary>
    private static bool IsInSource(IMethodSymbol methodSymbol)
        => methodSymbol.Locations.Any(location => location.IsInSource);

    /// <summary>
    /// Computes the old-index → new-index permutation produced by applying the sort
    /// rules to <paramref name="rootMethod"/>'s parameter list.
    /// </summary>
    private static int[] PermutationOf(IMethodSymbol rootMethod)
    {
        // OrderBy is stable, so an equal-group alphabetical tie keeps declaration order.
        int[] orderedOldIndices = Enumerable.Range(0, rootMethod.Parameters.Length)
            .OrderBy(oldIndex => GroupOf(
                rootMethod.Parameters[oldIndex],
                rootMethod.IsExtensionMethod && oldIndex == 0))
            .ThenBy(oldIndex => rootMethod.Parameters[oldIndex].Name, StringComparer.Ordinal)
            .ToArray();

        var permutation = new int[orderedOldIndices.Length];
        for (int newIndex = 0; newIndex < orderedOldIndices.Length; newIndex++)
        {
            permutation[orderedOldIndices[newIndex]] = newIndex;
        }
        return permutation;
    }

    /// <summary>
    /// Rebuilds the separated list, swapping in <paramref name="reordered"/> for the
    /// parameter nodes while leaving every separator token (and its trivia) in place.
    /// </summary>
    private static SeparatedSyntaxList<ParameterSyntax> RebuildKeepingSeparators(
        SeparatedSyntaxList<ParameterSyntax> original,
        ParameterSyntax[] reordered)
    {
        SyntaxNodeOrTokenList withSeparators = original.GetWithSeparators();
        var rebuilt = new List<SyntaxNodeOrToken>(withSeparators.Count);
        for (int slot = 0; slot < withSeparators.Count; slot++)
        {
            // Even slots are parameter nodes, odd slots are separators.
            rebuilt.Add(slot % 2 == 0 ? reordered[slot / 2] : withSeparators[slot]);
        }
        return SyntaxFactory.SeparatedList<ParameterSyntax>(rebuilt);
    }

    private static ParameterListSyntax SortParameters(ParameterListSyntax parameterList)
    {
        SeparatedSyntaxList<ParameterSyntax> parameters = parameterList.Parameters;
        if (parameters.Count < 2) return parameterList;

        ParameterSyntax[] sorted = parameters
            .OrderBy(GroupOf)
            .ThenBy(parameter => parameter.Identifier.ValueText, StringComparer.Ordinal)
            .ToArray();

        return parameterList.WithParameters(RebuildKeepingSeparators(parameters, sorted));
    }

    /// <summary>
    /// Walks the <see cref="IMethodSymbol.OverriddenMethod"/> chain to its top — the
    /// original <c>virtual</c>/<c>abstract</c> declaration the override descends from.
    /// </summary>
    private static IMethodSymbol TopmostOverridden(IMethodSymbol methodSymbol)
    {
        IMethodSymbol topmost = methodSymbol;
        while (topmost.OverriddenMethod is { } overridden)
        {
            topmost = overridden;
        }
        return topmost;
    }
}
