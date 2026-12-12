using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Shared parameter-reordering logic: family-root resolution and the canonical
/// permutation of a parameter list. Used by the whole-set parameter-reorder pre-pass
/// (<c>Csf.Workspace.WholeSetParameterReorder</c>) so the declaration-side ordering
/// rules live in exactly one place.
/// </summary>
/// <remarks>
/// <para>
/// CANONICAL ORDER. Every reorderable parameter — every parameter except a leading
/// <c>this</c>-extension receiver and a trailing <c>params</c> array — is sorted into
/// the canonical order: the <em>required</em> parameters alphabetised, then the
/// <em>optional</em> parameters (those with a default value) alphabetised as their own
/// group. A <c>CancellationToken</c> sorts last <em>within its own optionality group</em>
/// — a required token closes the required group, an optional token closes the optional
/// group — never to the absolute end, which would leave an optional parameter ahead of
/// the required token (CS1737).
/// The <c>this</c> receiver stays first and a <c>params</c> array stays syntactically
/// last (both language requirements). Because optional parameters can be reordered
/// among themselves, a call site that omits some optionals — or mixes named and
/// positional arguments — is rewritten by converting the affected arguments to named
/// form (see <c>Csf.Workspace.CallSiteAndDeclarationRewriter</c>); a call that passes
/// every parameter positionally and contiguously is a pure positional permutation.
/// </para>
/// <para>
/// CONSISTENT "SIGNATURE FAMILY" REORDERING. An interface member and all its
/// implementations, a <c>virtual</c>/<c>abstract</c> method and all its
/// <c>override</c>s, and the two halves of a <c>partial</c> method all share one
/// signature. Sorting any member independently would diverge from the rest of the
/// family (the parameter <em>names</em> differ, so an alphabetical sort lands on a
/// different order) and produce uncompilable code (CS0535 / CS0539 / CS0115). The
/// fix is to pick one canonical member — the <em>family root</em>, see
/// <see cref="FamilyRootOf"/> — and apply the same permutation, derived from the
/// root, to every member.
/// </para>
/// </remarks>
public static class ParameterReorder
{
    /// <summary>
    /// Applies <paramref name="permutation"/> to a separated list.
    /// <c>permutation[oldIndex]</c> is the slot the element at <paramref name="oldIndex"/>
    /// moves to. Whitespace belongs to the slots and comments to the elements. Each slot
    /// keeps its indentation and line breaks, so the list keeps its layout (a caller file
    /// outside the formatting scope is written exactly as the reorder leaves it). Each
    /// element takes along the comment lines above it, a comment ending its line after it
    /// (<c>a, // about a</c>, wherever Roslyn parked it: the element's trailing trivia or
    /// the comma's) and an inline label before it (<c>, /* b: */ b</c>). A moved line
    /// comment follows the comma after its element's new slot, or the element itself in
    /// the last slot. Until 2026-12-12 elements moved with their whitespace while the
    /// commas kept their comments, so a comment landed on another parameter.
    /// </summary>
    public static SeparatedSyntaxList<T> Apply<T>(
        SeparatedSyntaxList<T> elements,
        int[] permutation)
        where T : SyntaxNode
    {
        if (elements.Count != permutation.Length
            || IsIdentity(permutation))
        {
            return elements;
        }

        var count
            = elements
                .Count;

        var endOfLine
            = EndOfLineIn(
                elements);

        // Element-owned: the bare node, the comment lines above it, comments after it
        // on its line, comments ending its line, and an inline label before it.
        var cores
            = new T[count];

        var commentLines
            = new List<SyntaxTrivia>[count];

        var inlineComments
            = new List<SyntaxTrivia>[count];

        var lineComments
            = new List<SyntaxTrivia>[count];

        var labels
            = new List<SyntaxTrivia>[count];

        // Slot-owned: the indentation before an element and the whitespace or line
        // break after it.
        var indents
            = new List<SyntaxTrivia>[count];

        var slotEnds
            = new List<SyntaxTrivia>[count];

        for (
            var index = 0;
            index < count;
            index++)
        {
            lineComments[index]
                = [];

            labels[index]
                = [];
        }

        for (
            var index = 0;
            index < count;
            index++)
        {
            var element
                = elements[index];

            var leading
                = element
                    .GetLeadingTrivia();

            var indentStart
                = leading
                    .Count;

            while (indentStart > 0
                && leading[indentStart - 1]
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia))
            {
                indentStart--;
            }

            commentLines[index] =
            [
                ..leading
                    .Take(
                        indentStart)
            ];

            indents[index] =
            [
                ..leading
                    .Skip(
                        indentStart)
            ];

            var trailing
                = element
                    .GetTrailingTrivia();

            List<SyntaxTrivia> comments =
            [
                ..trailing
                    .Where(
                        IsComment)
            ];

            if (EndsLine(trailing))
            {
                lineComments[index]
                    .AddRange(
                        comments);

                inlineComments[index]
                    = [];

                slotEnds[index]
                    = comments.Count == 0
                        ? [
                            ..trailing
                        ]
                        : [
                            ..trailing
                                .Where(
                                    IsEndOfLine)
                        ];
            }
            else
            {
                inlineComments[index]
                    = SpacedComments(
                        comments);

                slotEnds[index]
                    = comments.Count == 0
                        ? [
                            ..trailing
                        ]
                        : [];
            }

            cores[index]
                = element
                    .WithLeadingTrivia(
                        SyntaxTriviaList.Empty)
                    .WithTrailingTrivia(
                        SyntaxTriviaList.Empty);
        }

        var separatorCount
            = elements
                .SeparatorCount;

        var separators
            = new SyntaxToken[separatorCount];

        var separatorEndsLine
            = new bool[separatorCount];

        for (
            var index = 0;
            index < separatorCount;
            index++)
        {
            var separator
                = elements
                    .GetSeparator(
                        index);

            var trailing
                = separator
                    .TrailingTrivia;

            List<SyntaxTrivia> comments =
            [
                ..trailing
                    .Where(
                        IsComment)
            ];

            SyntaxTriviaList bareTrailing;

            lineComments[index]
                .AddRange(
                    separator
                        .LeadingTrivia
                        .Where(
                            IsComment));

            separatorEndsLine[index]
                = EndsLine(
                    trailing);

            if (separatorEndsLine[index])
            {
                lineComments[index]
                    .AddRange(
                        comments);

                bareTrailing
                    = comments.Count == 0
                        ? trailing
                        : SyntaxFactory
                            .TriviaList(
                                trailing
                                    .Where(
                                        IsEndOfLine));
            }
            else if (index + 1 < count)
            {
                labels[index + 1]
                    .AddRange(
                        comments);

                bareTrailing
                    = WithoutInlineComments(
                        trailing);
            }
            else
            {
                // After a trailing comma: no element follows to take a label.
                bareTrailing
                    = trailing;
            }

            separators[index]
                = separator
                    .WithLeadingTrivia(
                        WithoutCommentLines(
                            separator.LeadingTrivia))
                    .WithTrailingTrivia(
                        bareTrailing);
        }

        var oldIndexAt
            = new int[count];

        for (
            var oldIndex = 0;
            oldIndex < count;
            oldIndex++)
        {
            oldIndexAt[permutation[oldIndex]]
                = oldIndex;
        }

        List<SyntaxNodeOrToken> rebuilt
            = new(
                count + separatorCount);

        for (
            var slot = 0;
            slot < count;
            slot++)
        {
            var oldIndex
                = oldIndexAt[slot];

            var moved
                = lineComments[oldIndex];

            var hasSeparator
                = slot < separatorCount;

            List<SyntaxTrivia> leading =
            [
                ..commentLines[oldIndex],
                ..indents[slot]
            ];

            List<SyntaxTrivia> trailing =
            [
                ..inlineComments[oldIndex]
            ];

            foreach (var label in labels[oldIndex])
            {
                leading
                    .Add(
                        label);

                leading
                    .Add(
                        SyntaxFactory.Space);
            }

            if (hasSeparator
                || moved.Count == 0)
            {
                trailing
                    .AddRange(
                        slotEnds[slot]);
            }
            else
            {
                // The last slot has no comma to carry the comment: it ends the element's
                // line, and what closes the list goes to the next line, indented like
                // the element's.
                trailing
                    .AddRange(
                        SpacedComments(
                            moved));

                List<SyntaxTrivia> lineBreaks =
                [
                    ..slotEnds[slot]
                        .Where(
                            IsEndOfLine)
                ];

                if (lineBreaks.Count > 0)
                {
                    trailing
                        .AddRange(
                            lineBreaks);
                }
                else
                {
                    trailing
                        .Add(
                            endOfLine);

                    if (slot > 0
                        && separatorEndsLine[slot - 1])
                    {
                        trailing
                            .AddRange(
                                indents[slot]);
                    }
                }
            }

            rebuilt
                .Add(
                    cores[oldIndex]
                        .WithLeadingTrivia(
                            leading)
                        .WithTrailingTrivia(
                            trailing));

            if (hasSeparator)
            {
                rebuilt
                    .Add(
                        moved.Count == 0
                            || slot == count - 1
                            ? separators[slot]
                            : WithLineComments(
                                endOfLine,
                                moved,
                                separators[slot]));
            }
        }

        return SyntaxFactory
            .SeparatedList<T>(
                rebuilt);
    }

    // The list's own line break (LF in the pipeline), or LF if it has none.
    private static SyntaxTrivia EndOfLineIn<T>(
        SeparatedSyntaxList<T> elements)
        where T : SyntaxNode
    {
        foreach (var item in elements
                .GetWithSeparators())
        {
            foreach (var trivia in item
                    .GetLeadingTrivia()
                    .Concat(
                        item.GetTrailingTrivia()))
            {
                if (IsEndOfLine(trivia))
                {
                    return trivia;
                }
            }
        }

        return SyntaxFactory.LineFeed;
    }

    private static bool IsEndOfLine(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.EndOfLineTrivia);

    private static bool EndsLine(
        SyntaxTriviaList trivia)
        => trivia
            .Any(
                IsEndOfLine);

    private static List<SyntaxTrivia> SpacedComments(
        IEnumerable<SyntaxTrivia> comments)
    {
        List<SyntaxTrivia> spaced
            = [];

        foreach (var comment in comments)
        {
            spaced
                .Add(
                    SyntaxFactory.Space);

            spaced
                .Add(
                    comment);
        }

        return spaced;
    }

    // Drops the comments from trivia within a line, keeping one space where a removed
    // comment leaves two side by side.
    private static SyntaxTriviaList WithoutInlineComments(
        SyntaxTriviaList trivia)
    {
        List<SyntaxTrivia> kept
            = [];

        foreach (var item in trivia)
        {
            if (IsComment(item)
                || item.IsKind(SyntaxKind.WhitespaceTrivia) && kept.Count > 0 && kept[^1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                continue;
            }

            kept
                .Add(
                    item);
        }

        return SyntaxFactory
            .TriviaList(
                kept);
    }

    private static bool IsComment(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia);

    // Drops each comment with the whitespace before it, and with its line break when it
    // stands on a line of its own (leading trivia always starts a line).
    private static SyntaxTriviaList WithoutCommentLines(
        SyntaxTriviaList trivia)
    {
        List<SyntaxTrivia> kept
            = [];

        for (
            var index = 0;
            index < trivia.Count;
            index++)
        {
            if (!IsComment(
                trivia[index]))
            {
                kept
                    .Add(
                        trivia[index]);

                continue;
            }

            if (kept.Count > 0
                && kept[^1]
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia))
            {
                kept
                    .RemoveAt(
                        kept.Count - 1);
            }

            if ((kept.Count == 0 || IsEndOfLine(kept[^1]))
                && index + 1
                    < trivia
                        .Count
                && IsEndOfLine(trivia[index + 1]))
            {
                index++;
            }
        }

        return SyntaxFactory
            .TriviaList(
                kept);
    }

    // The comma's line comments, then its line break: the list's own when the comma
    // ended a line before, else a new one.
    private static SyntaxToken WithLineComments(
        SyntaxTrivia endOfLine,
        List<SyntaxTrivia> lineComments,
        SyntaxToken separator)
    {
        var trailing
            = SpacedComments(
                lineComments);

        List<SyntaxTrivia> lineBreaks =
        [
            ..separator
                .TrailingTrivia
                .Where(
                    IsEndOfLine)
        ];

        trailing
            .AddRange(
                lineBreaks.Count > 0
                    ? lineBreaks
                    : [
                        endOfLine
                    ]);

        return separator
            .WithTrailingTrivia(
                trailing);
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of <paramref name="methodSymbol"/> — the
    /// canonical member whose parameter order the whole signature family follows.
    /// A partial method's two halves are distinct Roslyn symbols; both normalise to
    /// the DEFINITION part before the walk, so the halves share one root and one
    /// permutation (independently sorted halves would diverge — CS8795 — or
    /// oscillate between passes).
    /// </summary>
    public static IMethodSymbol FamilyRootOf(
        IMethodSymbol methodSymbol)
    {
        HashSet<IMethodSymbol> visited
            = new(
                SymbolEqualityComparer.Default);

        var root
            = DefinitionPartOf(
                methodSymbol);

        while (visited.Add(root))
        {
            var lifted
                = DefinitionPartOf(
                    InterfaceMemberOf(
                        TopmostOverridden(
                            root)));

            if (SymbolEqualityComparer.Default.Equals(lifted, root))
            {
                return root;
            }

            root
                = lifted;
        }

        return root;
    }

    // A partial method's canonical symbol: the definition part when `method` is an
    // implementation part, otherwise the method itself.
    private static IMethodSymbol DefinitionPartOf(
        IMethodSymbol method)
        => method
            .PartialDefinitionPart
            ?? method;

    private static IMethodSymbol InterfaceMemberOf(
        IMethodSymbol methodSymbol)
    {
        if (methodSymbol
                .ExplicitInterfaceImplementations is [
                { } explicitTarget
            ])
        {
            // An explicit implementation names its target directly — `void I1.M(…)`.
            // This also roots a default-interface-method explicit REimplementation in
            // a derived interface (`interface I2 : I1 { void I1.M(…) { } }`), which
            // the interface-container early-return below would otherwise self-root,
            // desyncing it from I1.M (CS0539).
            return explicitTarget;
        }

        if (methodSymbol.ContainingType.TypeKind == TypeKind.Interface)
        {
            return methodSymbol;
        }

        for (
            INamedTypeSymbol? type
                = methodSymbol
                    .ContainingType;
            type is not null;
            type = type.BaseType)
        {
            var iMethodSymbol
                = InterfaceMemberImplementedBy(
                    type,
                    methodSymbol);

            if (iMethodSymbol is not null)
            {
                return iMethodSymbol;
            }
        }

        return methodSymbol;
    }

    private static IMethodSymbol? InterfaceMemberImplementedBy(
        INamedTypeSymbol implementingType,
        IMethodSymbol methodSymbol)
        => implementingType
            .AllInterfaces
            .SelectMany(
                interfaceType =>
                    interfaceType
                        .GetMembers()
                        .OfType<IMethodSymbol>())
            .FirstOrDefault(
                interfaceMethod =>
                    SymbolEqualityComparer
                        .Default
                        .Equals(
                            implementingType
                                .FindImplementationForInterfaceMember(
                                    interfaceMethod),
                            methodSymbol));

    private static IMethodSymbol TopmostOverridden(
        IMethodSymbol methodSymbol)
    {
        var iMethodSymbol
            = DefinitionPartOf(
                methodSymbol);

        while (iMethodSymbol
                .OverriddenMethod is { } overridden)
        {
            iMethodSymbol
                = DefinitionPartOf(
                    overridden);
        }

        return iMethodSymbol;
    }

    /// <summary>
    /// Walks up to the <em>family root</em> of an indexer — the canonical indexer whose
    /// parameter order the whole signature family (an interface indexer + all its
    /// implementations, a <c>virtual</c>/<c>abstract</c> indexer + all its overrides)
    /// follows. Indexers carry no family-root walk of their own; their get/set accessor
    /// methods do, so resolution routes through <see cref="FamilyRootOf"/> on the accessor
    /// and back to that root accessor's owning indexer. Falls back to the indexer itself
    /// when it has no accessor or the accessor root is not an indexer property.
    /// </summary>
    public static IPropertySymbol IndexerFamilyRootOf(
        IPropertySymbol indexer)
    {
        // A partial indexer's two halves are distinct symbols (same problem as
        // partial methods) — normalise to the definition part so both halves
        // resolve to one root and one permutation.
        var canonicalIndexer
            = indexer
                .PartialDefinitionPart
                ?? indexer;

        var iMethodSymbol
            = canonicalIndexer
                .GetMethod
                ?? canonicalIndexer
                    .SetMethod;

        if (iMethodSymbol is null)
        {
            return canonicalIndexer;
        }

        return FamilyRootOf(iMethodSymbol).AssociatedSymbol as IPropertySymbol
            ?? canonicalIndexer;
    }

    /// <summary>
    /// True when every base type and interface of <paramref name="type"/> resolved
    /// to a real symbol. The file-set compilation carries no project references, so a
    /// type from a NuGet package or framework assembly arrives as an unresolved
    /// <see cref="TypeKind.Error"/> symbol. A method on a type with an unresolved base
    /// or interface might override or implement an external member csf cannot see;
    /// reordering such a method standalone would desync that invisible signature
    /// family (CS0115 / CS0534 / CS0535). Those methods must not be reordered.
    /// </summary>
    public static bool InheritanceIsResolved(
        INamedTypeSymbol type)
    {
        for (
            INamedTypeSymbol? baseType
                = type
                    .BaseType;
            baseType is not null;
            baseType = baseType.BaseType)
        {
            if (baseType.TypeKind == TypeKind.Error)
            {
                return false;
            }
        }

        return type
            .AllInterfaces
            .All(interfaceType => interfaceType.TypeKind != TypeKind.Error);
    }

    /// <summary>True when <paramref name="permutation"/> moves no element.</summary>
    public static bool IsIdentity(
        int[] permutation)
    {
        for (
            int index = 0;
            index < permutation.Length;
            index++)
        {
            if (permutation[index] != index)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reports whether <paramref name="symbol"/> is declared in the compilation's
    /// file set — its symbol has a source <see cref="Location"/>. A metadata-only symbol
    /// (e.g. <see cref="object.Equals(object)"/>) is not in source and cannot be reordered.
    /// </summary>
    public static bool IsInSource(
        ISymbol symbol)
        => symbol
            .Locations
            .Any(location => location.IsInSource);

    /// <summary>
    /// Every distinct family root <paramref name="methodSymbol"/> is linked to: the root
    /// of its override / interface walk (<see cref="FamilyRootOf"/>), EVERY interface
    /// member its override chain implements, and the root of every base method it
    /// <c>new</c>-hides. A single-element result is the normal case and its element
    /// equals <see cref="FamilyRootOf"/>. More than one element means the method
    /// <em>fuses</em> several signature families — one implicit implementation
    /// satisfying same-signature members of two interfaces, an override that also
    /// implements an interface member its base does not, or a hider whose hidden base
    /// member must stay positionally aligned with it. Fused families can only reorder
    /// as one unit, which the per-root reorder plan cannot express, so callers must
    /// block every linked family.
    /// </summary>
    public static IReadOnlyList<IMethodSymbol> LinkedFamilyRootsOf(
        IMethodSymbol methodSymbol)
    {
        List<IMethodSymbol> linkedRoots
            = new(
                1);

        AddDistinctRoot(
            FamilyRootOf(
                methodSymbol),
            linkedRoots);

        foreach (var interfaceMember in ImplementedInterfaceMembersOf(
                methodSymbol))
        {
            AddDistinctRoot(
                FamilyRootOf(
                    interfaceMember),
                linkedRoots);
        }

        foreach (var hiddenBaseMethod in HiddenBaseMethodsOf(methodSymbol))
        {
            AddDistinctRoot(
                FamilyRootOf(
                    hiddenBaseMethod),
                linkedRoots);
        }

        return linkedRoots;
    }

    private static void AddDistinctRoot(
        IMethodSymbol root,
        List<IMethodSymbol> roots)
    {
        if (roots
            .Any(
                existing =>
                    SymbolEqualityComparer
                        .Default
                        .Equals(
                            existing.OriginalDefinition,
                            root.OriginalDefinition)))
        {
            return;
        }

        roots
            .Add(
                root);
    }

    // Every interface method any member of `method`'s override chain implements,
    // resolved on the method's own declaring type (the most specific type whose
    // interface mapping can involve the chain). Unlike the FirstOrDefault walk in
    // InterfaceMemberOf, this collects ALL implemented members — a method
    // implementing members of two interfaces links two family roots.
    private static IEnumerable<IMethodSymbol> ImplementedInterfaceMembersOf(
        IMethodSymbol method)
    {
        // Explicit targets are named on the declaration itself and cover the
        // interface-container case too (a DIM explicit reimplementation).
        foreach (var explicitTarget in method
                .ExplicitInterfaceImplementations)
        {
            yield return explicitTarget;
        }

        var containingType
            = method
                .ContainingType;

        if (containingType is null
            || containingType.TypeKind == TypeKind.Interface)
        {
            yield break;
        }

        var overrideChain
            = OverrideChainOf(
                method);

        foreach (var interfaceMethod in containingType
                .AllInterfaces
                .SelectMany(
                    interfaceType =>
                        interfaceType
                            .GetMembers()
                            .OfType<IMethodSymbol>()))
        {
            if (containingType
                    .FindImplementationForInterfaceMember(
                        interfaceMethod) is IMethodSymbol implementation
                && overrideChain
                    .Contains(
                        implementation.OriginalDefinition))
            {
                yield return interfaceMethod;
            }
        }
    }

    // The method's override chain as original definitions, including BOTH halves
    // of any partial member on the chain — FindImplementationForInterfaceMember
    // returns the definition part, while the walk may start from the
    // implementation part.
    private static HashSet<ISymbol> OverrideChainOf(
        IMethodSymbol method)
    {
        HashSet<ISymbol> overrideChain
            = new(
                SymbolEqualityComparer.Default);

        var chainMember
            = DefinitionPartOf(
                method);

        while (true)
        {
            overrideChain
                .Add(
                    chainMember.OriginalDefinition);

            if (chainMember
                    .PartialImplementationPart is { } implementationPart)
            {
                overrideChain
                    .Add(
                        implementationPart.OriginalDefinition);
            }

            if (chainMember
                    .OverriddenMethod is not { } overridden)
            {
                return overrideChain;
            }

            chainMember
                = DefinitionPartOf(
                    overridden);
        }
    }

    // Every base-type method `method` HIDES: same name, same generic arity,
    // identical positional parameter types, and not overridden by `method`. A
    // hider and the member it hides must stay positionally aligned — when one
    // reorders alone the hide relationship silently changes (CS0109 is only a
    // warning, and base-typed call sites can silently rebind). A generic hider
    // whose parameter types involve its own type parameters is not matched
    // (conservative miss — its family may still reorder).
    private static IEnumerable<IMethodSymbol> HiddenBaseMethodsOf(
        IMethodSymbol method)
    {
        if (method
                .IsOverride
            || method.MethodKind != MethodKind.Ordinary)
        {
            yield break;
        }

        for (
            INamedTypeSymbol? baseType
                = method
                    .ContainingType
                    ?.BaseType;
            baseType is not null;
            baseType = baseType.BaseType)
        {
            foreach (var baseMethod in baseType
                    .GetMembers(
                        method.Name)
                    .OfType<IMethodSymbol>())
            {
                if (HidesBaseMethod(baseMethod, method))
                {
                    yield return baseMethod;
                }
            }
        }
    }

    private static bool HidesBaseMethod(
        IMethodSymbol baseMethod,
        IMethodSymbol method)
    {
        if (baseMethod.Arity != method.Arity
            || baseMethod.Parameters.Length != method.Parameters.Length)
        {
            return false;
        }

        for (
            int index = 0;
            index < method.Parameters.Length;
            index++)
        {
            if (!SymbolEqualityComparer
                .Default
                .Equals(
                    method.Parameters[index].Type,
                    baseMethod.Parameters[index].Type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Computes the old-index → new-index permutation for <paramref name="rootMethod"/>'s
    /// parameter list, applying the canonical-order rule (required group alphabetised,
    /// optional group alphabetised, a <c>CancellationToken</c> last within its optionality
    /// group; the <c>this</c> receiver and a <c>params</c> array are pinned).
    /// <c>permutation[oldIndex]</c> is
    /// the slot the parameter at <paramref name="oldIndex"/> moves to. The returned
    /// permutation is the identity when nothing moves.
    /// </summary>
    public static int[] PermutationOf(
        IMethodSymbol rootMethod)
    {
        var count
            = rootMethod
                .Parameters
                .Length;

        var permutation
            = new int[count];

        for (
            int index = 0;
            index < count;
            index++)
        {
            permutation[index]
                = index;
        }

        if (count < 2)
        {
            return permutation;
        }

        (
            int start,
            int end)
            = ReorderableBlock(
                rootMethod);

        if (end - start < 2)
        {
            return permutation;
        }

        var orderedOldIndices
            = Enumerable
                .Range(
                    start,
                    end - start)
                .OrderBy(oldIndex => GroupRank(rootMethod.Parameters[oldIndex]))
                .ThenBy(
                    oldIndex => rootMethod.Parameters[oldIndex].Name,
                    StringComparer.Ordinal)
                .ToArray();

        for (
            int offset = 0;
            offset < orderedOldIndices.Length;
            offset++)
        {
            permutation[orderedOldIndices[offset]]
                = start + offset;
        }

        return permutation;
    }

    // The reorderable block is every parameter after any leading this-extension
    // receiver and before a trailing params array. Both endpoints are language
    // requirements that pin those parameters in place; everything between is sorted.
    private static (int Start, int End) ReorderableBlock(
        IMethodSymbol method)
    {
        var start
            = method
                .IsExtensionMethod
                ? 1
                : 0;

        var end
            = method
                .Parameters
                .Length;

        if (end > start
            && method
                .Parameters[end - 1]
                .IsParams)
        {
            end--;
        }

        return (
            start,
            end);
    }

    // The canonical-order group of a parameter. A CancellationToken sorts last WITHIN its
    // optionality group, never to the absolute end: a required CancellationToken (rank 1)
    // closes the required group — placing it after an optional parameter would leave that
    // optional ahead of a required parameter (CS1737) — while an optional CancellationToken
    // (rank 3) closes the optional group. Required non-token params are rank 0, optional
    // non-token params rank 2. A `params` array never reaches here (it is pinned outside
    // the reorderable block).
    private static int GroupRank(
        IParameterSymbol parameter)
    {
        var isOptional
            = parameter
                .IsOptional
                || parameter
                    .HasExplicitDefaultValue;

        if (IsCancellationToken(parameter))
        {
            return isOptional
                ? 3
                : 1;
        }

        return isOptional
            ? 2
            : 0;
    }

    // The file-set compilation has no project references, so a type may fail to bind
    // and arrive as an IErrorTypeSymbol. Match on the simple name only so an
    // unresolved CancellationToken still sorts last.
    private static bool IsCancellationToken(
        IParameterSymbol parameter)
        => parameter.Type.Name == "CancellationToken";
}
