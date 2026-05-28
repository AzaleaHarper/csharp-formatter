using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared machinery for the per-file member-rename rewriters
/// (<see cref="AsyncSuffixRewriter"/>, <see cref="BoolPrefixRewriter"/>): plan a set of
/// private-member renames, then rename each declaration and every in-file reference —
/// identifier names AND generic names — in step. A subclass decides WHICH members to
/// rename and their new names by overriding <see cref="PlanRenames"/>; this base owns the
/// reference rewriting, the safety predicates independent of the rename rule, and the
/// warning channel.
/// </summary>
/// <remarks>
/// CORRECTNESS. Only a <c>private</c> member is provably file-local, so only private
/// members are renamed; an externally-referenceable member is recorded on
/// <see cref="Warnings"/> instead (a per-file rewriter cannot see cross-file callers). A
/// member whose name is fixed by a contract (override / interface implementation) or
/// split across a partial type's fragments is left alone — see
/// <see cref="RenameWouldDesynchronize"/>. A reference hidden in an inactive <c>#if</c>
/// branch is invisible to this pass, so the subclass consults
/// <see cref="MightAppearInDisabledText"/> before scheduling a member with such a name.
/// </remarks>
public abstract class MemberRenameRewriter
    : CSharpSyntaxRewriter,
    IWarningSource
{
    private DisabledTextGuard _disabledTextGuard
        = DisabledTextGuard.None;

    private readonly List<string> _warnings
        = [];

    protected MemberRenameRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        Model
            = model;
    }

    protected SemanticModel Model { get; }

    /// <summary>The members scheduled for rename, keyed by their declaring symbol.</summary>
    protected Dictionary<ISymbol, string> Renames { get; }
        = new(SymbolEqualityComparer.Default);

    public IReadOnlyList<string> Warnings
        => _warnings;

    // Any member referenceable from another file — anything not `private`. The per-file
    // rewriter renames a declaration and its in-file references only, so renaming an
    // internal/protected/public member leaves cross-file callers dangling (CS1061 / CS0117).
    protected static bool IsExternallyReferenceable(
        ISymbol symbol)
        => symbol.DeclaredAccessibility != Accessibility.Private;

    // The C# program entry point: semantically, Roslyn's Compilation.GetEntryPoint(default).
    // In csf today the per-project compilation uses the loader's default OutputKind
    // (DynamicallyLinkedLibrary), where GetEntryPoint returns null — so the syntactic
    // `static Main` arm is the ACTIVE guard. The semantic arm is forward-looking defense
    // for a future loader change that sets OutputKind to Console/WindowsApplication.
    // Either match ⇒ skip rename. Top-level statements compile to a synthetic entry point
    // with no source method declaration and so are unaffected by either branch.
    protected bool IsProgramEntryPoint(
        IMethodSymbol symbol)
        => SymbolEqualityComparer
                .Default
                .Equals(
                    symbol,
                    Model
                        .Compilation
                        .GetEntryPoint(
                            default))
            || (symbol.IsStatic && symbol.Name == "Main");

    /// <summary>
    /// Whether <paramref name="name"/> might appear in an inactive <c>#if</c> branch of
    /// the file being rewritten — disabled text this pass cannot see, so a member with
    /// that name must not be renamed (its hidden reference would dangle, CS0103). Valid
    /// only after <see cref="PlanRenames"/> has been entered.
    /// </summary>
    protected bool MightAppearInDisabledText(
        string name)
        => _disabledTextGuard
            .MightReference(
                name);

    /// <summary>
    /// Populates <see cref="Renames"/> (and any <see cref="Warnings"/>) for the file.
    /// Called once per compilation unit, after the disabled-text guard is initialised.
    /// </summary>
    protected abstract void PlanRenames(
        CompilationUnitSyntax compilationUnit);

    // True when the member's name is fixed by something this per-file pass cannot follow:
    // an override / virtual / abstract member or an interface implementation (renaming
    // desynchronises it from the contract its name is bound to), or a member of a partial
    // type whose other fragments — and callers — live in files this pass does not see
    // (renaming the declaration would leave those callers dangling, CS0103).
    protected static bool RenameWouldDesynchronize(
        ISymbol symbol)
        => symbol
            .IsOverride
            || symbol
                .IsVirtual
            || symbol
                .IsAbstract
            || ImplementsInterfaceMember(
                symbol)
            || DeclaredInPartialType(
                symbol);

    private static bool ImplementsInterfaceMember(
        ISymbol symbol)
    {
        var iNamedTypeSymbol
            = symbol
                .ContainingType;

        // Only an interface member of the SAME NAME can be implicitly implemented by this
        // member — pre-filtering on the cheap name check avoids the costly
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
    /// The new identifier token for a renamed declaration, or <paramref name="identifier"/>
    /// unchanged when <paramref name="declaredSymbol"/> is not scheduled for rename — so a
    /// subclass can unconditionally re-apply it without disturbing untouched declarations.
    /// </summary>
    protected SyntaxToken RenamedDeclaration(
        ISymbol? declaredSymbol,
        SyntaxToken identifier)
        => declaredSymbol is { } symbol && Renames.TryGetValue(symbol, out string? newName)
            ? RenamedToken(
                newName,
                identifier)
            : identifier;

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

    /// <summary>Records a member the spec says to warn about rather than rename.</summary>
    protected void Warn(
        string message)
        => _warnings
            .Add(
                message);

    // The declaration symbol Renames is keyed by (what GetDeclaredSymbol produced). An
    // extension method invoked with reduced syntax — `x.And(y)` — resolves to the REDUCED
    // symbol, whose OriginalDefinition is the reduced form, NOT the unreduced static method
    // declared in source; unwrap ReducedFrom first so the extension call site matches its
    // (renamed) declaration (MoreLINQ Merge.cs's `task.And(enumerator)`, CS1061).
    private static ISymbol DeclaredDefinitionOf(
        ISymbol symbol)
        => symbol is IMethodSymbol
        {
            ReducedFrom: { } reducedFrom
        }
            ? reducedFrom
                .OriginalDefinition
            : symbol
                .OriginalDefinition;

    // A rename is safe only if csf can resolve every reference to the member. When the
    // file's semantic model is incomplete — a missing reference leaves a call unbound, as
    // MoreLINQ Merge.cs's `task.And(...)` resolves to no symbol at all — renaming the
    // declaration would orphan that call (CS1061). Drop any planned rename whose name also
    // occurs as a wholly-unresolved reference (no symbol AND no candidates), leaving the
    // member untouched. Dropping a rename only ever prevents an edit, so it cannot itself
    // break code; in a fully-bound file no name is unresolved and nothing is dropped.
    private void DropRenamesWithUnresolvableReferences(
        CompilationUnitSyntax compilationUnit)
    {
        if (Renames.Count == 0)
        {
            return;
        }

        HashSet<string> plannedNames
            = new(
                Renames
                    .Keys
                    .Select(symbol => symbol.Name),
                StringComparer.Ordinal);

        HashSet<string> unresolvableNames
            = new(
                StringComparer.Ordinal);

        foreach (SimpleNameSyntax name in compilationUnit.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var identifier
                = name
                    .Identifier
                    .ValueText;

            if (!plannedNames.Contains(identifier)
                || unresolvableNames.Contains(identifier))
            {
                continue;
            }

            var symbolInfo
                = Model
                    .GetSymbolInfo(
                        name);

            if (symbolInfo.Symbol is null
                && symbolInfo.CandidateSymbols.IsEmpty)
            {
                unresolvableNames
                    .Add(
                        identifier);
            }
        }

        foreach (var symbol in Renames.Keys.Where(symbol => unresolvableNames.Contains(symbol.Name)).ToList())
        {
            Renames
                .Remove(
                    symbol);
        }
    }

    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (node is CompilationUnitSyntax compilationUnit)
        {
            _disabledTextGuard
                = DisabledTextGuard.ForNode(
                    compilationUnit);

            PlanRenames(
                compilationUnit);

            DropRenamesWithUnresolvableReferences(
                compilationUnit);

            // Fast path: with nothing to rename, skip the whole traversal — the
            // per-identifier GetSymbolInfo lookups would be pure overhead.
            if (Renames.Count == 0)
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
        // identifier name). Renaming only the identifier token keeps the type-argument
        // list intact.
        return RenameFor(
            node) is { } newName
            ? genericNameSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        genericNameSyntax
                            .Identifier))
            : genericNameSyntax;
    }

    public override SyntaxNode? VisitIdentifierName(
        IdentifierNameSyntax node)
    {
        var identifierNameSyntax
            = (IdentifierNameSyntax)base
                .VisitIdentifierName(
                    node)!;

        return RenameFor(
            node) is { } newName
            ? identifierNameSyntax
                .WithIdentifier(
                    RenamedToken(
                        newName,
                        identifierNameSyntax
                            .Identifier))
            : identifierNameSyntax;
    }

    // The new name for a simple-name reference — identifier or generic name — to a renamed
    // member, or null.
    //
    // OriginalDefinition: a call to a generic method binds to the CONSTRUCTED symbol (type
    // args inferred), not the declared definition Renames is keyed by — so a generic
    // method's declaration would rename while its call sites did not (CS0103).
    //
    // CandidateSymbols fallback: csf's per-file compilation can fail overload resolution on
    // a call whose surrounding context does not fully bind — e.g. a nested lambda whose
    // delegate type depends on other inferred types — leaving Symbol null with the intended
    // method still in CandidateSymbols (MediatR's NextWrapper, CS0103/CS1662). The candidate
    // identifies the member, so the reference renames in step with its declaration. Both are
    // no-ops for an ordinary fully-resolved reference — a field or property is its own
    // original definition with no candidates.
    private string? RenameFor(
        SimpleNameSyntax node)
    {
        var symbolInfo
            = Model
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
            if (Renames.TryGetValue(DeclaredDefinitionOf(symbol), out string? newName))
            {
                return newName;
            }
        }

        return null;
    }
}
