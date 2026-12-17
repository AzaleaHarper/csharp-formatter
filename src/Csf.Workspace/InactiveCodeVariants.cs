using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// One real compilation built with some of the <c>#if</c> symbols its code names switched
/// (#308): the parameter reorder binds and rewrites its code as that build would, the code no
/// real compilation compiles included.
/// </summary>
/// <param name="Compilation">
/// The real compilation with its trees whose conditions name a switched symbol re-parsed with
/// them switched, and its references to projects of the set pointed at their build with the
/// same symbols switched.
/// </param>
/// <param name="Base">The index of the real compilation it is built from.</param>
/// <param name="Switched">The symbols it switches: a defined one undefined, any other defined.</param>
/// <param name="OnlyHere">Per re-parsed tree, the code it compiles that no real compilation does, in order.</param>
/// <param name="ReparsedTrees">Per real tree the variant re-parsed, its tree here.</param>
internal sealed record InactiveCodeVariant(
    CSharpCompilation Compilation,
    int Base,
    IReadOnlyList<string> Switched,
    IReadOnlyDictionary<SyntaxTree, IReadOnlyList<TextSpan>> OnlyHere,
    IReadOnlyDictionary<SyntaxTree, SyntaxTree> ReparsedTrees)
{
    /// <summary>
    /// The variant's tree of the file <paramref name="baseTree"/> holds in its real
    /// compilation: the same tree when the variant did not re-parse it.
    /// </summary>
    public SyntaxTree VariantTreeOf(
        SyntaxTree baseTree)
        => ReparsedTrees
            .GetValueOrDefault(
                baseTree)
            ?? baseTree;
}

/// <summary>
/// An <c>#if</c> branch, or the part of one, that no variant compiles: no symbol set turns it
/// on (<c>#if false</c>), or it does not parse with its symbols defined. csf leaves it as written.
/// </summary>
/// <param name="Tree">A real compilation's tree of the file.</param>
internal sealed record UnreachedCode(
    SyntaxTree Tree,
    TextSpan Span);

/// <summary>
/// A compilation whose code can be built with more symbols than csf switches in every
/// combination: it switches each alone, so a call two of them take over together goes unseen.
/// </summary>
/// <param name="Tree">A tree whose conditions name one of them.</param>
/// <param name="Position">Its first conditional directive.</param>
internal sealed record UncombinedSymbols(
    SyntaxTree Tree,
    int Position,
    IReadOnlyList<string> Symbols);

/// <summary>
/// The variants of a set of compilations, the inactive code none of them compiles, and the
/// compilations whose symbols they do not combine.
/// </summary>
internal sealed record InactiveCode(
    IReadOnlyList<InactiveCodeVariant> Variants,
    IReadOnlyList<UnreachedCode> Unreached,
    IReadOnlyList<UncombinedSymbols> Uncombined);

/// <summary>
/// Builds, per compilation, a variant for every combination of the <c>#if</c> symbols that can
/// change what its code binds to (#308): those its own conditions name, and those of the
/// conditions around declarations in the projects it references, whose overloads, types and
/// <c>using</c>s its calls may bind to. A variant points those references at the referenced
/// project's variant with the same symbols switched, as one build switches them for every
/// project. Code inside a member's body in another project binds nothing here, so its symbols
/// do not count; nor do those the compilations of one file define apart (a target framework's).
/// </summary>
internal static class InactiveCodeVariants
{
    /// <summary>
    /// Up to this many symbols a compilation is built with every combination of them switched
    /// (15 variants); past it each is switched alone.
    /// </summary>
    public const int CombinedSymbolLimit
        = 4;

    public static InactiveCode For(
        IReadOnlyList<CSharpCompilation> compilations)
        => new Builder(
            compilations)
            .Build();

    // True when the code's braces, its directive lines left out, never close more than they
    // open and all close: switching its branch on cannot move other code in or out of a body.
    private static bool BracesPairUp(
        SyntaxTree tree,
        TextSpan code)
    {
        var lines
            = tree
                .GetText()
                .GetSubText(
                    code)
                .Lines
                .Select(
                    line => line
                        .ToString())
                .Where(
                    line => !line
                        .TrimStart()
                        .StartsWith(
                            '#'));

        var depth
            = 0;

        foreach (var token in SyntaxFactory
            .ParseTokens(
                string
                    .Join(
                        "\n",
                        lines)))
        {
            depth
                += token
                    .Kind() switch
                {
                    SyntaxKind.CloseBraceToken => -1,
                    SyntaxKind.OpenBraceToken => 1,
                    _ => 0,
                };

            if (depth < 0)
            {
                return false;
            }
        }

        return depth == 0;
    }

    // Every non-empty combination of the symbols, the smallest first, or each alone past
    // CombinedSymbolLimit.
    private static IEnumerable<IReadOnlyList<string>> Combinations(
        IReadOnlyList<string> symbols)
    {
        if (symbols.Count > CombinedSymbolLimit)
        {
            return symbols
                .Select(
                    symbol => (IReadOnlyList<string>)[
                        symbol
                    ]);
        }

        return Enumerable
            .Range(
                1,
                (1 << symbols.Count) - 1)
            .Select(
                mask => (IReadOnlyList<string>)symbols
                    .Where(
                        (_, position) => (mask & 1 << position) != 0)
                    .ToList())
            .OrderBy(
                combination => combination
                    .Count);
    }

    private static HashSet<string> ConditionSymbols(
        SyntaxNode root)
        => ConditionalDirectives(
            root)
            .SelectMany(
                ConditionSymbolsOf)
            .ToHashSet(
                StringComparer.Ordinal);

    private static IEnumerable<ConditionalDirectiveTriviaSyntax> ConditionalDirectives(
        SyntaxNode root)
        => root
            .ContainsDirectives
            ? root
                .DescendantTrivia(
                    descendIntoTrivia: true)
                .Select(
                    trivia => trivia
                        .GetStructure())
                .OfType<ConditionalDirectiveTriviaSyntax>()
            : [];

    private static IEnumerable<string> ConditionSymbolsOf(
        ConditionalDirectiveTriviaSyntax directive)
        => directive
            .Condition
            .DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Select(
                identifier => identifier
                    .Identifier
                    .ValueText);

    // Per compilation, its references to compilations of the set, by reference identity.
    private static List<(CompilationReference Reference, int Index)>[] InSetReferences(
        IReadOnlyList<CSharpCompilation> compilations)
    {
        Dictionary<Compilation, int> indexOf
            = new(
                ReferenceEqualityComparer.Instance);

        for (
            var index = 0;
            index < compilations.Count;
            index++)
        {
            indexOf[compilations[index]]
                = index;
        }

        return compilations
            .Select(
                compilation => compilation
                    .References
                    .OfType<CompilationReference>()
                    .Where(
                        reference => indexOf
                            .ContainsKey(
                                reference
                                    .Compilation))
                    .Select(
                        reference => (
                            reference,
                            indexOf[reference.Compilation]))
                    .ToList())
            .ToArray();
    }

    // True when the code sits inside the body of one member, accessor, local function or
    // lambda, or in one top-level statement: what it declares or calls is seen nowhere else.
    private static bool IsInsideABody(
        SyntaxNode root,
        TextSpan code)
    {
        var node
            = root
                .FindToken(
                    code
                        .Start)
                .Parent;

        while (node is not null
            && !node
                .Span
                .Contains(
                    code))
        {
            node
                = node
                    .Parent;
        }

        for (
            ;
            node is not null;
            node = node.Parent)
        {
            switch (node)
            {
                case BlockSyntax
                    or ArrowExpressionClauseSyntax
                    when node
                        .Parent is BaseMethodDeclarationSyntax
                            or AccessorDeclarationSyntax
                            or LocalFunctionStatementSyntax
                            or AnonymousFunctionExpressionSyntax
                            or BasePropertyDeclarationSyntax:
                case AnonymousFunctionExpressionSyntax:
                case GlobalStatementSyntax:
                {
                    return true;
                }
                case MemberDeclarationSyntax:
                case CompilationUnitSyntax:
                {
                    return false;
                }
            }
        }

        return false;
    }

    private static HashSet<string>[] NewSets(
        int count)
        => Enumerable
            .Range(
                0,
                count)
            .Select(
                _ => new HashSet<string>(
                    StringComparer.Ordinal))
            .ToArray();

    // Each file's trees, one per compilation that compiles it, in compilation order. A tree
    // with no path is a file of its own.
    private static List<List<(int Index, SyntaxTree Tree)>> ParsesByFile(
        IReadOnlyList<CSharpCompilation> compilations)
    {
        Dictionary<object, List<(int Index, SyntaxTree Tree)>> parsesByFile
            = new();

        for (
            var index = 0;
            index < compilations.Count;
            index++)
        {
            foreach (var tree in compilations[index]
                .SyntaxTrees)
            {
                if (!tree
                    .GetRoot()
                    .ContainsDirectives)
                {
                    continue;
                }

                object file
                    = tree.FilePath.Length > 0
                        ? tree
                            .FilePath
                        : tree;

                if (!parsesByFile
                    .TryGetValue(
                        file,
                        out var parses))
                {
                    parses
                        = new();

                    parsesByFile[file]
                        = parses;
                }

                parses
                    .Add(
                        (
                            index,
                            tree));
            }
        }

        return [
            ..parsesByFile
                .Values
        ];
    }

    // The parts of each span of first that no span of second covers, in order.
    private static List<TextSpan> Subtract(
        IReadOnlyList<TextSpan> first,
        IEnumerable<TextSpan> second)
    {
        var cuts
            = second
                .OrderBy(
                    span => span
                        .Start)
                .ToList();

        List<TextSpan> remaining
            = new();

        foreach (var span in first)
        {
            var start
                = span
                    .Start;

            foreach (var cut in cuts)
            {
                if (cut.End <= start
                    || cut.Start >= span.End)
                {
                    continue;
                }

                if (cut.Start > start)
                {
                    remaining
                        .Add(
                            TextSpan
                                .FromBounds(
                                    start,
                                    cut
                                        .Start));
                }

                start
                    = Math
                        .Max(
                            start,
                            cut
                                .End);
            }

            if (start < span.End)
            {
                remaining
                    .Add(
                        TextSpan
                            .FromBounds(
                                start,
                                span
                                    .End));
            }
        }

        return remaining;
    }

    private sealed class Builder
    {
        private readonly IReadOnlyList<CSharpCompilation> _compilations;

        // Per compilation, the symbols the conditions around its declarations name, and then
        // those of every project it references.
        private readonly HashSet<string>[] _declarationNamed;

        private readonly HashSet<string>[] _framework;

        private readonly List<(CompilationReference Reference, int Index)>[]
            _inSetReferences;

        // Per tree of a file with code no real compilation compiles: that code.
        private readonly Dictionary<SyntaxTree, IReadOnlyList<TextSpan>>
            _inactiveByTree
                = new();

        private readonly List<(
            List<SyntaxTree> Trees,
            IReadOnlyList<TextSpan> Inactive)>
                _inactiveFiles
                    = new();

        // Per compilation, the symbols its own conditions name.
        private readonly HashSet<string>[] _named;

        private readonly Dictionary<
            (int Index, string Switched),
            InactiveCodeVariant?>
                _variants
                    = new();

        public Builder(
            IReadOnlyList<CSharpCompilation> compilations)
        {
            _compilations
                = compilations;

            _named
                = NewSets(
                    compilations
                        .Count);

            _declarationNamed
                = NewSets(
                    compilations
                        .Count);

            _framework
                = NewSets(
                    compilations
                        .Count);

            _inSetReferences
                = InSetReferences(
                    compilations);
        }

        public InactiveCode Build()
        {
            foreach (var parses in ParsesByFile(
                _compilations))
            {
                ReadFile(
                    parses);
            }

            for (
                var index = 0;
                index < _compilations.Count;
                index++)
            {
                _named[index]
                    .ExceptWith(
                        _framework[index]);
            }

            var reachable
                = new HashSet<string>?[_compilations.Count];

            for (
                var index = 0;
                index < _compilations.Count;
                index++)
            {
                _declarationNamed[index]
                    = ReachableDeclarationSymbols(
                        index,
                        reachable);
            }

            List<UncombinedSymbols> uncombined
                = new();

            for (
                var index = 0;
                index < _compilations.Count;
                index++)
            {
                var symbols
                    = _named[index]
                        .Union(
                            _declarationNamed[index])
                        .Order(
                            StringComparer.Ordinal)
                        .ToList();

                if (symbols.Count > CombinedSymbolLimit
                    && FirstDirectiveNaming(
                        index,
                        symbols) is { } directive)
                {
                    uncombined
                        .Add(
                            new UncombinedSymbols(
                                directive
                                    .SyntaxTree,
                                directive
                                    .SpanStart,
                                symbols));
                }

                foreach (var switched in Combinations(
                    symbols))
                {
                    VariantFor(
                        index,
                        switched);
                }
            }

            var variants
                = _variants
                    .OrderBy(
                        entry => entry
                            .Key
                            .Index)
                    .ThenBy(
                        entry => entry
                            .Key
                            .Switched,
                        StringComparer.Ordinal)
                    .Select(
                        entry => entry
                            .Value)
                    .OfType<InactiveCodeVariant>()
                    .ToList();

            return new InactiveCode(
                variants,
                Unreached(
                    variants),
                uncombined);
        }

        // One file's trees: the code no real compilation compiles, the symbols its
        // compilations define apart, and per compilation the symbols its conditions name.
        private void ReadFile(
            List<(int Index, SyntaxTree Tree)> parses)
        {
            var compiled
                = parses
                    .Where(
                        parse => !SyntaxTreeErrors
                            .HasError(
                                parse
                                    .Tree))
                    .ToList();

            var inactive
                = UncompiledCode
                    .InactiveEverywhere(
                        [
                            ..compiled
                                .Select(
                                    parse => parse
                                        .Tree)
                        ]);

            if (inactive.Count > 0)
            {
                _inactiveFiles
                    .Add(
                        (
                            [
                                ..compiled
                                    .Select(
                                        parse => parse
                                            .Tree)
                            ],
                            inactive));

                foreach (var (_, tree) in compiled)
                {
                    _inactiveByTree[tree]
                        = inactive;
                }
            }

            var definedApart
                = DefinedApart(
                    parses);

            foreach (var (index, tree) in parses)
            {
                _framework[index]
                    .UnionWith(
                        definedApart);

                var root
                    = tree
                        .GetRoot();

                var regions
                    = BranchConfigurations
                        .Regions(
                            root);

                if (regions is null)
                {
                    continue;
                }

                // A branch whose braces do not pair up can move other code out of a body.
                var bodiesHold
                    = regions
                        .All(
                            region => BracesPairUp(
                                tree,
                                region
                                    .Code));

                foreach (var region in regions)
                {
                    _named[index]
                        .UnionWith(
                            region
                                .Symbols);

                    if (!bodiesHold
                        || !IsInsideABody(
                            root,
                            region
                                .Code))
                    {
                        _declarationNamed[index]
                            .UnionWith(
                                region
                                    .Symbols);
                    }
                }
            }
        }

        // The symbols some compilations of a file define and others do not: a target framework's,
        // switched by the compilations themselves.
        private static HashSet<string> DefinedApart(
            List<(int Index, SyntaxTree Tree)> parses)
        {
            var symbolSets
                = parses
                    .Select(
                        parse => ((CSharpParseOptions)parse
                            .Tree
                            .Options)
                            .PreprocessorSymbolNames
                            .ToHashSet(
                                StringComparer.Ordinal))
                    .ToList();

            var apart
                = symbolSets
                    .SelectMany(
                        symbols => symbols)
                    .ToHashSet(
                        StringComparer.Ordinal);

            foreach (var symbols in symbolSets)
            {
                apart
                    .ExceptWith(
                        symbols
                            .Where(
                                symbol => symbolSets
                                    .All(
                                        other => other
                                            .Contains(
                                                symbol))));
            }

            return apart;
        }

        // The symbols around declarations in the compilation and every project it references,
        // but for those its own compilations define apart: a build of it never switches them.
        private HashSet<string> ReachableDeclarationSymbols(
            int index,
            HashSet<string>?[] reachable)
        {
            if (reachable[index] is { } known)
            {
                return known;
            }

            HashSet<string> symbols
                = new(
                    _declarationNamed[index],
                    StringComparer.Ordinal);

            // Set before the walk: project references do not cycle, but a broken set must not
            // recurse forever.
            reachable[index]
                = symbols;

            foreach (var (_, referenced) in _inSetReferences[index])
            {
                symbols
                    .UnionWith(
                        ReachableDeclarationSymbols(
                            referenced,
                            reachable));
            }

            symbols
                .ExceptWith(
                    _framework[index]);

            return symbols;
        }

        // The first conditional directive naming one of the symbols, in the compilation's own
        // trees and then in those of the projects it references.
        private ConditionalDirectiveTriviaSyntax? FirstDirectiveNaming(
            int index,
            IReadOnlyList<string> symbols)
        {
            HashSet<int> seen
                = new();

            Queue<int> pending
                = new(
                    [
                        index
                    ]);

            while (pending
                .TryDequeue(
                    out var next))
            {
                if (!seen
                    .Add(
                        next))
                {
                    continue;
                }

                foreach (var tree in _compilations[next]
                    .SyntaxTrees)
                {
                    if (ConditionalDirectives(
                            tree
                                .GetRoot())
                            .FirstOrDefault(
                                directive => ConditionSymbolsOf(
                                    directive)
                                    .Any(
                                        symbols
                                            .Contains)) is { } directive)
                    {
                        return directive;
                    }
                }

                foreach (var (_, referenced) in _inSetReferences[next])
                {
                    pending
                        .Enqueue(
                            referenced);
                }
            }

            return null;
        }

        private InactiveCodeVariant? VariantFor(
            int index,
            IReadOnlyList<string> switched)
        {
            var key
                = (
                    index,
                    string
                        .Join(
                            ",",
                            switched));

            if (_variants
                .TryGetValue(
                    key,
                    out var built))
            {
                return built;
            }

            var compilation
                = _compilations[index];

            var variant
                = compilation;

            Dictionary<SyntaxTree, IReadOnlyList<TextSpan>> onlyHere
                = new();

            Dictionary<SyntaxTree, SyntaxTree> reparsedTrees
                = new();

            foreach (var tree in compilation
                .SyntaxTrees)
            {
                if (Reparsed(
                        switched,
                        tree) is not { } variantTree)
                {
                    continue;
                }

                variant
                    = variant
                        .ReplaceSyntaxTree(
                            tree,
                            variantTree);

                reparsedTrees[tree]
                    = variantTree;

                if (_inactiveByTree
                    .TryGetValue(
                        tree,
                        out var inactive)
                    && Subtract(
                        inactive,
                        UncompiledCode
                            .InactiveSpans(
                                variantTree)) is
                    {
                        Count: > 0
                    } spans)
                {
                    onlyHere[variantTree]
                        = spans;
                }
            }

            var repointed
                = false;

            foreach (var (reference, referenced) in _inSetReferences[index])
            {
                var referencedSwitched
                    = switched
                        .Where(
                            _declarationNamed[referenced]
                                .Contains)
                        .ToList();

                if (referencedSwitched.Count == 0
                    || VariantFor(
                        referenced,
                        referencedSwitched) is not { } peer)
                {
                    continue;
                }

                variant
                    = variant
                        .ReplaceReference(
                            reference,
                            peer
                                .Compilation
                                .ToMetadataReference(
                                    reference
                                        .Properties
                                        .Aliases,
                                    reference
                                        .Properties
                                        .EmbedInteropTypes));

                repointed
                    = true;
            }

            var result
                = reparsedTrees.Count == 0
                    && !repointed
                    ? null
                    : new InactiveCodeVariant(
                        variant,
                        index,
                        switched,
                        onlyHere,
                        reparsedTrees);

            _variants[key]
                = result;

            return result;
        }

        // The tree read with the symbols switched, or null when its conditions name none of
        // them or it does not parse so: that build leaves it as its compilation reads it.
        private static SyntaxTree? Reparsed(
            IReadOnlyList<string> switched,
            SyntaxTree tree)
        {
            var root
                = tree
                    .GetRoot();

            if (!root
                .ContainsDirectives
                || !ConditionSymbols(
                    root)
                    .Overlaps(
                        switched))
            {
                return null;
            }

            var parseOptions
                = (CSharpParseOptions)tree
                    .Options;

            HashSet<string> symbols
                = new(
                    parseOptions
                        .PreprocessorSymbolNames,
                    StringComparer.Ordinal);

            symbols
                .SymmetricExceptWith(
                    switched);

            var variantTree
                = CSharpSyntaxTree
                    .ParseText(
                        tree
                            .GetText(),
                        parseOptions
                            .WithPreprocessorSymbols(
                                symbols
                                    .Order(
                                        StringComparer.Ordinal)),
                        tree
                            .FilePath);

            return SyntaxTreeErrors
                .HasError(
                    variantTree)
                ? null
                : variantTree;
        }

        // Per file, the inactive code that no variant compiles, one span per stretch.
        private List<UnreachedCode> Unreached(
            List<InactiveCodeVariant> variants)
        {
            List<UnreachedCode> unreached
                = new();

            foreach (var (trees, inactive) in _inactiveFiles)
            {
                var reached
                    = variants
                        .SelectMany(
                            variant => trees
                                .SelectMany(
                                    tree => variant
                                        .OnlyHere
                                        .GetValueOrDefault(
                                            variant
                                                .VariantTreeOf(
                                                    tree))
                                        ?? []));

                unreached
                    .AddRange(
                        Subtract(
                            inactive,
                            reached)
                            .Select(
                                span => new UnreachedCode(
                                    trees[0],
                                    span)));
            }

            return unreached;
        }
    }
}
