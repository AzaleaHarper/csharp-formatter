using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The set of simple names by which a reorder candidate can be NAMED at a reference site,
/// collected across the whole workspace after candidate collection. The safety gate
/// (<see cref="ReorderPlanner"/> phase 2) consults it to SKIP binding any reference whose
/// syntactic name cannot match a candidate. Binding each reference (<c>GetSymbolInfo</c>)
/// is the gate's dominant cost, and on a typical set the candidate names are a tiny
/// fraction of all identifiers — so most references are skipped without ever binding.
/// </summary>
/// <remarks>
/// A reference can only BLOCK a candidate if it NAMES that candidate, so a reference whose
/// identifier text is in none of these sets is provably irrelevant to the gate. Three name
/// kinds, matching the three reference shapes the gate inspects that carry a name:
/// <list type="bullet">
/// <item>method / local-function candidates → the method's own name (invocation callee,
/// bare method-group / <c>nameof</c>);</item>
/// <item>constructor candidates → the CONSTRUCTED TYPE's name (<c>new T(...)</c>), because a
/// constructor reference names its type, not <c>.ctor</c>;</item>
/// <item>a candidate named <c>Add</c> → <see cref="HasAddCandidate"/>, because a collection
/// initializer calls <c>Add</c> IMPLICITLY (no <c>Add</c> token appears in syntax), so the
/// gate must inspect every collection initializer whenever an <c>Add</c> candidate exists.</item>
/// <item>an indexer candidate → <see cref="HasIndexerCandidate"/>, because an element access
/// (<c>x[a, b]</c>) references it IMPLICITLY (no name token appears in syntax), so the gate
/// must inspect every element access whenever an indexer candidate exists — this is where the
/// positional-accessor veto (#285) catches a mocked multi-parameter indexer.</item>
/// </list>
/// Target-typed <c>new(...)</c> names no type syntactically, so the gate always inspects it
/// regardless of this set.
/// </remarks>
internal sealed class ReorderCandidateNames
{
    /// <summary>
    /// The method a collection initializer or expression calls with no token naming it.
    /// </summary>
    internal const string CollectionAddMethodName
        = "Add";

    /// <summary>
    /// Upper bound on the candidate-name count for which <see cref="TreeTextPrefilterNames"/>
    /// engages. Per-tree text scanning costs O(names × source length); past a handful of
    /// names (a cold, candidate-rich run) the per-node walk the prefilter replaces is
    /// cheaper, so the prefilter switches itself off.
    /// </summary>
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
    /// Every constructor family key — the block set for a NAMELESS creation
    /// (target-typed <c>new(...)</c>) that binds to an empty answer.
    /// </summary>
    public IReadOnlyCollection<string> AllConstructorFamilyKeys
        => _familyKeysByConstructedTypeName.Count == 0
            ? EmptyKeys
            : _familyKeysByConstructedTypeName
                .Values
                .SelectMany(keys => keys)
                .ToArray();

    /// <summary>
    /// The simple names of the types that declare a candidate: a tree that spells one may hand
    /// the type to reflection (a <c>typeof</c>, a marked type argument) without naming a member.
    /// </summary>
    public IReadOnlyCollection<string> DeclaringTypeNames
        => _familyKeysByDeclaringTypeName
            .Keys;

    /// <summary>
    /// True when any candidate is an <c>Add</c> method — a collection initializer then calls
    /// it implicitly, so the gate cannot name-filter collection initializers away.
    /// </summary>
    public bool HasAddCandidate { get; private set; }

    /// <summary>
    /// True when any candidate could be a collection builder method, which a collection
    /// expression's <c>with(…)</c> calls without naming it.
    /// </summary>
    public bool HasCollectionBuilderShapedCandidate { get; private set; }

    /// <summary>
    /// True when any candidate is an indexer — an element access then references it
    /// implicitly, so the gate cannot name-filter element accesses away (the #285 veto).
    /// </summary>
    public bool HasIndexerCandidate { get; private set; }

    /// <summary>
    /// True when every candidate is a named method or local function, so a tree whose text
    /// holds none of the names cannot reference one: no <c>Add</c> candidate, no collection
    /// builder, no indexer, no constructor (<see cref="TreeTextPrefilterNames"/>).
    /// </summary>
    private bool PrefilterIsSound
        => !HasAddCandidate
            && !HasCollectionBuilderShapedCandidate
            && !HasIndexerCandidate
            && _constructedTypeNames.Count == 0;

    /// <summary>
    /// The candidate method names to use as a per-TREE text pre-filter in the safety gate,
    /// or null when tree-level filtering is unsound or unprofitable. Non-null ONLY when
    /// every candidate is a named method / local function — no <c>Add</c> candidate (a
    /// collection initializer references it with no token), no collection builder (nor does
    /// <c>with(…)</c>), no indexer (element accesses are nameless), no constructor (a
    /// target-typed <c>new(...)</c> names no type) — and the name count is small. A tree
    /// whose source text contains NONE of these names cannot reference any candidate in any
    /// bindable shape (every remaining reference form — invocation callee, bare method
    /// group, <c>nameof</c> — carries the name as an identifier token, and an identifier's
    /// text always appears in the source), so the gate skips the tree without walking or
    /// binding it.
    /// </summary>
    public IReadOnlyCollection<string>? TreeTextPrefilterNames
        => PrefilterIsSound
            && _methodNames.Count >= 1
            && _methodNames.Count <= TreeTextPrefilterMaxNames
            ? _methodNames
            : null;

    /// <summary>Records the gate-relevant name(s) of one reorder candidate symbol.</summary>
    public void Add(
        ISymbol candidate)
    {
        // A member of a type is reachable through `typeof` of that type; a local function is
        // no member of its type.
        if (candidate is not IMethodSymbol
            {
                MethodKind: MethodKind.LocalFunction
            }
            && candidate.ContainingType is { } declaringType)
        {
            RecordFamilyKey(
                candidate,
                _familyKeysByDeclaringTypeName,
                declaringType.Name);
        }

        if (candidate is not IMethodSymbol method)
        {
            // Indexer (IPropertySymbol): referenced via element access, which carries no
            // name token — flag its presence so the gate inspects every element access.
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
                method.Name);

        HasCollectionBuilderShapedCandidate
            |= IsCollectionBuilderShaped(
                method);

        RecordFamilyKey(
            method,
            _familyKeysByMethodName,
            method.Name);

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
                containingType.Name);

        RecordFamilyKey(
            constructor,
            _familyKeysByConstructedTypeName,
            containingType.Name);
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
    /// Every candidate family key reachable by this method simple name — the
    /// NAME-LEVEL block set (#307): a reference that names a candidate but binds
    /// to a TOTALLY empty answer (missing metadata references — the private preview
    /// ran before its NuGet restore and reordered a declaration whose callers
    /// could not resolve) cannot block by symbol, so it blocks every family it
    /// could have named. Correctness over coverage.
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

    /// <summary>True when a constructor candidate constructs a type with this simple name.</summary>
    public bool MatchesConstructedTypeName(
        string name)
        => _constructedTypeNames
            .Contains(
                name);

    /// <summary>True when a type with this simple name declares a candidate.</summary>
    public bool MatchesDeclaringTypeName(
        string name)
        => _familyKeysByDeclaringTypeName
            .ContainsKey(
                name);

    /// <summary>True when a method / local-function candidate has this name.</summary>
    public bool MatchesMethodName(
        string name)
        => _methodNames
            .Contains(
                name);
}
