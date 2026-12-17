using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// The declaration-side parameter-reordering rules shared with the whole-set reorder pre-pass:
/// family-root resolution and the canonical permutation of a parameter list (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// Canonical order: the required parameters alphabetised, then the optional ones alphabetised
/// as their own group, a <c>CancellationToken</c> last within its own group rather than at the
/// absolute end, where it would leave an optional parameter ahead of a required one (CS1737).
/// A <c>this</c> receiver stays first and a <c>params</c> array last, as the language requires.
/// </para>
/// <para>
/// An interface member and its implementations, a <c>virtual</c> method and its overrides, and
/// the two halves of a <c>partial</c> method share one signature, but not their parameter
/// names, so sorting each alone would diverge from the rest of the family and not compile
/// (CS0535, CS0539, CS0115). One member, the family root (<see cref="FamilyRootOf"/>),
/// therefore supplies the permutation applied to every member.
/// </para>
/// </remarks>
public static class ParameterReorder
{
    /// <summary>
    /// Applies <paramref name="permutation"/> to a separated list: <c>permutation[oldIndex]</c>
    /// is the slot the element at <c>oldIndex</c> moves to.
    /// </summary>
    /// <remarks>
    /// Whitespace belongs to the slots and comments to the elements: a caller file outside the
    /// formatting scope is written exactly as the reorder leaves it, so each slot keeps its
    /// indentation and line breaks, while a comment must travel with the parameter it speaks of,
    /// wherever Roslyn parked it (the element's trailing trivia or the comma's).
    /// </remarks>
    public static SeparatedSyntaxList<T> Apply<T>(
        SeparatedSyntaxList<T> elements,
        int[] permutation)
        where T : SyntaxNode
    {
        if (elements.Count != permutation.Length
            || IsIdentity(
                permutation))
        {
            return elements;
        }

        var count
            = elements
                .Count;

        var endOfLine
            = EndOfLineIn(
                elements);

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
                        CommentTrivia.IsPlain)
            ];

            if (EndsLine(
                trailing))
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
                        CommentTrivia.IsPlain)
            ];

            SyntaxTriviaList bareTrailing;

            lineComments[index]
                .AddRange(
                    separator
                        .LeadingTrivia
                        .Where(
                            CommentTrivia.IsPlain));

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
            else if (index + 1
                < count)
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
                bareTrailing
                    = trailing;
            }

            separators[index]
                = separator
                    .WithLeadingTrivia(
                        WithoutCommentLines(
                            separator
                                .LeadingTrivia))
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
                // The last slot has no comma to carry the comment, so it ends the element's line
                // and the list's closer moves to the next line.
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
                            || slot
                                == count - 1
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
                    item
                        .GetTrailingTrivia()))
            {
                if (IsEndOfLine(
                    trivia))
                {
                    return trivia;
                }
            }
        }

        return SyntaxFactory.LineFeed;
    }

    private static bool EndsLine(
        SyntaxTriviaList trivia)
        => trivia
            .Any(
                IsEndOfLine);

    private static SyntaxTriviaList WithoutInlineComments(
        SyntaxTriviaList trivia)
    {
        List<SyntaxTrivia> kept
            = [];

        foreach (var item in trivia)
        {
            if (CommentTrivia
                .IsPlain(
                    item)
                || item
                    .IsKind(
                        SyntaxKind.WhitespaceTrivia)
                    && kept.Count > 0
                    && kept[^1]
                        .IsKind(
                            SyntaxKind.WhitespaceTrivia))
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

    // Leading trivia always starts a line.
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
            if (!CommentTrivia
                .IsPlain(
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

            if ((kept.Count == 0
                || IsEndOfLine(
                    kept[^1]))
                && index + 1
                    < trivia
                        .Count
                && IsEndOfLine(
                    trivia[index + 1]))
            {
                index++;
            }
        }

        return SyntaxFactory
            .TriviaList(
                kept);
    }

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

    private static bool IsEndOfLine(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.EndOfLineTrivia);

    /// <summary>
    /// Walks up to the family root of <paramref name="methodSymbol"/>, the member whose
    /// parameter order the whole signature family follows.
    /// </summary>
    /// <remarks>
    /// A partial method's two halves are distinct symbols; both normalise to the definition part
    /// first, or independently sorted halves would diverge (CS8795) or oscillate between passes.
    /// </remarks>
    public static IMethodSymbol FamilyRootOf(
        IMethodSymbol methodSymbol)
    {
        HashSet<IMethodSymbol> visited
            = new(
                SymbolEqualityComparer.Default);

        var root
            = DefinitionPartOf(
                methodSymbol);

        while (visited
            .Add(
                root))
        {
            var lifted
                = DefinitionPartOf(
                    InterfaceMemberOf(
                        TopmostOverridden(
                            root)));

            if (SymbolEqualityComparer
                .Default
                .Equals(
                    lifted,
                    root))
            {
                return root;
            }

            root
                = lifted;
        }

        return root;
    }

    private static IMethodSymbol InterfaceMemberOf(
        IMethodSymbol methodSymbol)
    {
        if (methodSymbol
                .ExplicitInterfaceImplementations is [
                { } explicitTarget
            ])
        {
            // Checked before the interface-container return below, which would otherwise
            // self-root an explicit reimplementation in a derived interface
            // (`interface I2 : I1 { void I1.M(…) { } }`) and desync it from I1.M (CS0539).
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
                interfaceType => interfaceType
                    .GetMembers()
                    .OfType<IMethodSymbol>())
            .FirstOrDefault(
                interfaceMethod => SymbolEqualityComparer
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
    /// Walks up to the family root of an indexer, resolved through <see cref="FamilyRootOf"/> on
    /// an accessor and back to that root accessor's indexer; the indexer itself when it has no
    /// accessor or the accessor root is not an indexer.
    /// </summary>
    public static IPropertySymbol IndexerFamilyRootOf(
        IPropertySymbol indexer)
    {
        // A partial indexer's halves are distinct symbols, as a partial method's are.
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
    /// Returns true when every base type and interface of <paramref name="type"/> resolved to a
    /// real symbol. A method on a type with an unresolved base might override or implement a
    /// member csf cannot see, and reordering it alone would desync that family (CS0115, CS0535).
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
            .All(
                interfaceType => interfaceType.TypeKind != TypeKind.Error);
    }

    /// <summary>Returns true when <paramref name="permutation"/> moves no element.</summary>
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
    /// Returns true when <paramref name="symbol"/> is declared in source; a metadata-only symbol
    /// cannot be reordered.
    /// </summary>
    public static bool IsInSource(
        ISymbol symbol)
        => symbol
            .Locations
            .Any(
                location => location
                    .IsInSource);

    /// <summary>
    /// Every distinct family root <paramref name="methodSymbol"/> is linked to: its own root,
    /// every interface member its override chain implements, and the root of every base method
    /// it hides. More than one element means the method fuses several families, which could only
    /// reorder as one unit; the per-root plan cannot express that, so callers block them all.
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

        foreach (var hiddenBaseMethod in HiddenBaseMethodsOf(
            methodSymbol))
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
                existing => SymbolEqualityComparer
                    .Default
                    .Equals(
                        existing
                            .OriginalDefinition,
                        root
                            .OriginalDefinition)))
        {
            return;
        }

        roots
            .Add(
                root);
    }

    // Resolved on the method's own declaring type, the most specific type whose interface mapping
    // can involve the chain; all implemented members, since a method implementing members of two
    // interfaces links two roots.
    private static IEnumerable<IMethodSymbol> ImplementedInterfaceMembersOf(
        IMethodSymbol method)
    {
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
                interfaceType => interfaceType
                    .GetMembers()
                    .OfType<IMethodSymbol>()))
        {
            if (containingType
                .FindImplementationForInterfaceMember(
                    interfaceMethod) is IMethodSymbol implementation
                && overrideChain
                    .Contains(
                        implementation
                            .OriginalDefinition))
            {
                yield return interfaceMethod;
            }
        }
    }

    // Both halves of a partial member are included: FindImplementationForInterfaceMember returns
    // the definition part while the walk may start from the implementation part.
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
                    chainMember
                        .OriginalDefinition);

            if (chainMember
                    .PartialImplementationPart is { } implementationPart)
            {
                overrideChain
                    .Add(
                        implementationPart
                            .OriginalDefinition);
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

    private static IMethodSymbol DefinitionPartOf(
        IMethodSymbol method)
        => method
            .PartialDefinitionPart
            ?? method;

    // A hider and the member it hides must stay positionally aligned: when one reorders alone the
    // hide relationship silently changes (CS0109 is only a warning, and base-typed call sites can
    // rebind). A generic hider whose parameter types involve its own type parameters is not
    // matched, a conservative miss.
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
                    method
                        .Name)
                .OfType<IMethodSymbol>())
            {
                if (HidesBaseMethod(
                    baseMethod,
                    method))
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
                    method
                        .Parameters[index]
                        .Type,
                    baseMethod
                        .Parameters[index]
                        .Type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Computes the canonical-order permutation of <paramref name="rootMethod"/>'s parameters:
    /// <c>permutation[oldIndex]</c> is the slot the parameter at <c>oldIndex</c> moves to, the
    /// identity when nothing moves.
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

        if (end - start
            < 2)
        {
            return permutation;
        }

        var orderedOldIndices
            = Enumerable
                .Range(
                    start,
                    end - start)
                .OrderBy(
                    oldIndex => GroupRank(
                        rootMethod
                            .Parameters[oldIndex]))
                .ThenBy(
                    oldIndex => rootMethod
                        .Parameters[oldIndex]
                        .Name,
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

    // A CancellationToken closes its own optionality group rather than the whole list: after an
    // optional parameter, a required token would leave that optional ahead of a required one
    // (CS1737).
    private static int GroupRank(
        IParameterSymbol parameter)
    {
        var isOptional
            = parameter
                .IsOptional
                || parameter
                    .HasExplicitDefaultValue;

        if (IsCancellationToken(
            parameter))
        {
            return isOptional
                ? 3
                : 1;
        }

        return isOptional
            ? 2
            : 0;
    }

    // The simple name only, so a CancellationToken the compilation cannot bind still sorts last.
    private static bool IsCancellationToken(
        IParameterSymbol parameter)
        => parameter.Type.Name == "CancellationToken";
}
