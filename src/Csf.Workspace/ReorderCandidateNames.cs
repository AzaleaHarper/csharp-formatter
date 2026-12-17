using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The simple names by which a reorder candidate can be named at a reference site, over
/// the whole workspace. Binding a reference is the safety gate's dominant cost and the
/// candidate names are a tiny fraction of all identifiers, so the gate binds only a
/// reference whose name could match a candidate: a reference blocks a candidate only by
/// naming it.
/// </summary>
/// <remarks>
/// A constructor is named by its type (<c>new T(...)</c>). A collection initializer calls
/// <c>Add</c>, an element access an indexer and a target-typed <c>new(...)</c> a
/// constructor with no name token at all, so the gate inspects every one of those
/// whenever such a candidate exists (<see cref="HasAddCandidate"/>,
/// <see cref="HasIndexerCandidate"/>).
/// </remarks>
internal sealed class ReorderCandidateNames
{
    /// <summary>
    /// The method a collection initializer or expression calls with no token naming it.
    /// </summary>
    internal const string CollectionAddMethodName
        = "Add";

    // Scanning a tree's text costs O(names × length); past a handful of names the node
    // walk the prefilter would replace is cheaper.
    private const int TreeTextPrefilterMaxNames
        = 16;

    private static readonly string[] EmptyKeys
        = [];

    private readonly HashSet<string> _constructedTypeNames
        = new(
            StringComparer.Ordinal);

    private readonly Dictionary<string, HashSet<string>>
        _familyKeysByConstructedTypeName
            = new(
                StringComparer.Ordinal);

    private readonly Dictionary<string, HashSet<string>>
        _familyKeysByDeclaringTypeName
            = new(
                StringComparer.Ordinal);

    private readonly Dictionary<string, HashSet<string>> _familyKeysByMethodName
        = new(
            StringComparer.Ordinal);

    private readonly HashSet<string> _methodNames
        = new(
            StringComparer.Ordinal);

    /// <summary>
    /// Every constructor family: the block set for a target-typed <c>new(...)</c> that binds
    /// to nothing, since it names no type.
    /// </summary>
    public IReadOnlyCollection<string> AllConstructorFamilyKeys
        => _familyKeysByConstructedTypeName.Count == 0
            ? EmptyKeys
            : _familyKeysByConstructedTypeName
                .Values
                .SelectMany(
                    keys => keys)
                .ToArray();

    /// <summary>
    /// The simple names of the types that declare a candidate: a tree that spells one may hand
    /// the type to reflection (a <c>typeof</c>, a marked type argument) without naming a member.
    /// </summary>
    public IReadOnlyCollection<string> DeclaringTypeNames
        => _familyKeysByDeclaringTypeName
            .Keys;

    public bool HasAddCandidate { get; private set; }

    /// <summary>
    /// Whether any candidate could be a collection builder method, which a collection
    /// expression's <c>with(…)</c> calls without naming it.
    /// </summary>
    public bool HasCollectionBuilderShapedCandidate { get; private set; }

    public bool HasIndexerCandidate { get; private set; }

    // Only a named method or local function is referenced by a token that spells its name.
    private bool PrefilterIsSound
        => !HasAddCandidate
            && !HasCollectionBuilderShapedCandidate
            && !HasIndexerCandidate
            && _constructedTypeNames.Count == 0;

    /// <summary>
    /// The names a tree's text must hold one of to reference any candidate, so the gate
    /// skips a tree without walking it; null when a candidate can be referenced with no
    /// name token or the names are too many to scan for.
    /// </summary>
    public IReadOnlyCollection<string>? TreeTextPrefilterNames
        => PrefilterIsSound
            && _methodNames.Count >= 1
            && _methodNames.Count <= TreeTextPrefilterMaxNames
            ? _methodNames
            : null;

    public void Add(
        ISymbol candidate)
    {
        // A member of a type is reachable through `typeof` of that type; a local function is
        // no member of its type.
        if (candidate is not IMethodSymbol
        {
            MethodKind: MethodKind.LocalFunction
        }
            && candidate
                .ContainingType is { } declaringType)
        {
            RecordFamilyKey(
                candidate,
                _familyKeysByDeclaringTypeName,
                declaringType
                    .Name);
        }

        if (candidate is not IMethodSymbol method)
        {
            if (candidate is IPropertySymbol
                {
                    IsIndexer: true
                })
            {
                HasIndexerCandidate
                    = true;
            }

            return;
        }

        if (method.MethodKind == MethodKind.Constructor)
        {
            AddConstructedTypeName(
                method);

            return;
        }

        _methodNames
            .Add(
                method
                    .Name);

        HasCollectionBuilderShapedCandidate
            |= IsCollectionBuilderShaped(
                method);

        RecordFamilyKey(
            method,
            _familyKeysByMethodName,
            method
                .Name);

        HasAddCandidate
            |= method.Name == CollectionAddMethodName;
    }

    private void AddConstructedTypeName(
        IMethodSymbol constructor)
    {
        if (!(constructor
            .ContainingType is { } containingType))
        {
            return;
        }

        _constructedTypeNames
            .Add(
                containingType
                    .Name);

        RecordFamilyKey(
            constructor,
            _familyKeysByConstructedTypeName,
            containingType
                .Name);
    }

    private static void RecordFamilyKey(
        ISymbol candidate,
        Dictionary<string, HashSet<string>> familyKeysByName,
        string name)
    {
        if (!familyKeysByName
            .TryGetValue(
                name,
                out var keys))
        {
            keys
                = new(
                    StringComparer.Ordinal);

            familyKeysByName[name]
                = keys;
        }

        keys
            .Add(
                FamilyKey
                    .Of(
                        candidate));
    }

    /// <summary>The constructor analogue of <see cref="FamilyKeysForMethodName"/>.</summary>
    public IReadOnlyCollection<string> FamilyKeysForConstructedTypeName(
        string name)
        => _familyKeysByConstructedTypeName
            .TryGetValue(
                name,
                out var keys)
            ? keys
            : EmptyKeys;

    /// <summary>
    /// Every candidate family key a type with this simple name declares: the block set for a
    /// <c>typeof</c> of such a type that binds to nothing.
    /// </summary>
    public IReadOnlyCollection<string> FamilyKeysForDeclaringTypeName(
        string name)
        => _familyKeysByDeclaringTypeName
            .TryGetValue(
                name,
                out var keys)
            ? keys
            : EmptyKeys;

    /// <summary>
    /// Every candidate family a method of this name belongs to: a reference that names a
    /// candidate but binds to nothing (a missing metadata reference) cannot block by
    /// symbol, so it blocks every family it could have named.
    /// </summary>
    public IReadOnlyCollection<string> FamilyKeysForMethodName(
        string name)
        => _familyKeysByMethodName
            .TryGetValue(
                name,
                out var keys)
            ? keys
            : EmptyKeys;

    /// <summary>
    /// A text that is the same for two instances exactly when they hold the same names, family
    /// keys and flags, so a plan gated under one set of names can be told from a plan gated
    /// under another (<see cref="ReorderPlanCache"/>).
    /// </summary>
    public string Fingerprint()
    {
        System.Text.StringBuilder text
            = new();

        text
            .Append(
                HasAddCandidate
                    ? "add;"
                    : ";")
            .Append(
                HasCollectionBuilderShapedCandidate
                    ? "builder;"
                    : ";")
            .Append(
                HasIndexerCandidate
                    ? "indexer;"
                    : ";");

        AppendSorted(
            text,
            "constructed",
            _constructedTypeNames);

        AppendSorted(
            text,
            "methods",
            _methodNames);

        AppendKeyed(
            _familyKeysByConstructedTypeName,
            "byConstructed",
            text);

        AppendKeyed(
            _familyKeysByDeclaringTypeName,
            "byDeclaring",
            text);

        AppendKeyed(
            _familyKeysByMethodName,
            "byMethod",
            text);

        return text
            .ToString();
    }

    private static void AppendKeyed(
        Dictionary<string, HashSet<string>> familyKeysByName,
        string label,
        System.Text.StringBuilder text)
    {
        foreach (var name in familyKeysByName
            .Keys
            .Order(
                StringComparer.Ordinal))
        {
            AppendSorted(
                text,
                $"{label}:{name}",
                familyKeysByName[name]);
        }
    }

    private static void AppendSorted(
        System.Text.StringBuilder text,
        string label,
        HashSet<string> names)
    {
        text
            .Append(
                label)
            .Append(
                '=');

        foreach (var name in names
            .Order(
                StringComparer.Ordinal))
        {
            text
                .Append(
                    name)
                .Append(
                    ',');
        }

        text
            .Append(
                '\n');
    }

    // A builder method is static and takes the elements as a trailing ReadOnlySpan<T>.
    internal static bool IsCollectionBuilderShaped(
        IMethodSymbol method)
        => method
            .IsStatic
            && method
                .Parameters
                .LastOrDefault()
                ?.Type is INamedTypeSymbol
            {
                Name: "ReadOnlySpan",
                Arity: 1
            };

    public bool MatchesConstructedTypeName(
        string name)
        => _constructedTypeNames
            .Contains(
                name);

    public bool MatchesDeclaringTypeName(
        string name)
        => _familyKeysByDeclaringTypeName
            .ContainsKey(
                name);

    public bool MatchesMethodName(
        string name)
        => _methodNames
            .Contains(
                name);
}
