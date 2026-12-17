using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// The source text of the reorder's file set that no compilation compiles: every line of a
/// file no compilation parses without an error, read for the names in it. The rewriter never
/// touches such a file, so a call in it keeps its old argument order and binds to the
/// reordered parameters once the file is fixed; it cannot be bound, so a name in it blocks by
/// name, as a call that binds to nothing does (#307): every family the name could reach. A
/// type alias can be declared in compiled code and used in the broken file, so the aliases of
/// every tree are read too: <c>new B(3, 4)</c> constructs <c>Box</c> when a compiled
/// <c>global using B = Box;</c> says so. The branches of an <c>#if</c> that no compilation of
/// their file compiles are bound in a variant compilation instead (#308,
/// <see cref="InactiveCodeVariants"/>); <see cref="InactiveEverywhere"/> finds them.
/// </summary>
internal static class UncompiledCode
{
    // What `new B(…)` or `[B(…)]` constructs through an alias; a static call through one
    // (`B.Make(1, 2)`) spells the method's own name. Using directives sit in a compilation
    // unit or a namespace only, so the walk enters nothing else.
    public static Dictionary<string, HashSet<string>> AliasTargets(
        List<SyntaxTree> trees)
    {
        Dictionary<string, HashSet<string>> aliasTargets
            = new(
                StringComparer.Ordinal);

        foreach (var tree in trees)
        {
            foreach (var usingDirective in tree
                .GetRoot()
                .DescendantNodes(
                    node => node is CompilationUnitSyntax
                        or BaseNamespaceDeclarationSyntax)
                .OfType<UsingDirectiveSyntax>())
            {
                if (usingDirective
                    .Alias is not { } alias
                    || ConstructedName(
                        usingDirective
                            .NamespaceOrType) is not { } constructedName)
                {
                    continue;
                }

                if (!aliasTargets
                    .TryGetValue(
                        alias
                            .Name
                            .Identifier
                            .ValueText,
                        out var targets))
                {
                    targets
                        = new(
                            StringComparer.Ordinal);

                    aliasTargets[alias.Name.Identifier.ValueText]
                        = targets;
                }

                targets
                    .Add(
                        constructedName);
            }
        }

        return aliasTargets;
    }

    // The type a name ends in (`Ns.Box<int>` is Box): an alias of a tuple, an array or a
    // pointer names nothing a constructor call could reach.
    private static string? ConstructedName(
        TypeSyntax type)
        => type switch
        {
            QualifiedNameSyntax qualified => ConstructedName(
                qualified
                    .Right),
            AliasQualifiedNameSyntax aliasQualified => ConstructedName(
                aliasQualified
                    .Name),
            SimpleNameSyntax simple => simple
                .Identifier
                .ValueText,
            _ => null,
        };

    /// <summary>
    /// What the code compiled nowhere among <paramref name="trees"/> could reference. The
    /// trees of one file (one per compilation that contains it) share its path; a tree with
    /// no path stands for a file of its own.
    /// </summary>
    public static UncompiledReferences In(
        IEnumerable<SyntaxTree> trees)
    {
        UncompiledReferences references
            = new();

        var treeList
            = trees
                .ToList();

        foreach (var fileTrees in treeList
            .GroupBy(
                tree => tree.FilePath.Length > 0
                    ? tree
                        .FilePath
                    : (object)tree))
        {
            ReadFile(
                fileTrees
                    .ToList(),
                references);
        }

        references
            .NameAliasTargets(
                AliasTargets(
                    treeList));

        return references;
    }

    private static void ReadFile(
        List<SyntaxTree> fileTrees,
        UncompiledReferences references)
    {
        if (fileTrees
            .Any(
                tree => !SyntaxTreeErrors
                    .HasError(
                        tree)))
        {
            return;
        }

        references
            .Read(
                fileTrees[0]
                    .GetText()
                    .ToString());
    }

    /// <summary>
    /// What the code of <paramref name="span"/>, compiled nowhere, could reference, the
    /// aliases of <paramref name="aliasTargets"/> followed.
    /// </summary>
    public static UncompiledReferences InSpan(
        SyntaxTree tree,
        TextSpan span,
        Dictionary<string, HashSet<string>> aliasTargets)
    {
        UncompiledReferences references
            = new();

        references
            .Read(
                tree
                    .GetText()
                    .ToString(
                        span));

        references
            .NameAliasTargets(
                aliasTargets);

        return references;
    }

    /// <summary>
    /// The text of the <c>#if</c> branches that every tree of one file leaves off, in order:
    /// code no compilation of the file compiles. Empty when no tree parses without an error.
    /// </summary>
    public static IReadOnlyList<TextSpan> InactiveEverywhere(
        IReadOnlyList<SyntaxTree> fileTrees)
    {
        var compiled
            = fileTrees
                .Where(
                    tree => !SyntaxTreeErrors
                        .HasError(
                            tree))
                .ToList();

        if (compiled.Count == 0)
        {
            return [];
        }

        var inactive
            = InactiveSpans(
                compiled[0]);

        foreach (var tree in compiled
            .Skip(
                1))
        {
            if (inactive.Count == 0)
            {
                break;
            }

            inactive
                = Intersect(
                    inactive,
                    InactiveSpans(
                        tree));
        }

        return inactive;
    }

    // The text inside a span of both lists; each list is in order and its spans do not
    // overlap.
    private static List<TextSpan> Intersect(
        List<TextSpan> first,
        List<TextSpan> second)
    {
        List<TextSpan> both
            = new();

        var firstIndex
            = 0;

        var secondIndex
            = 0;

        while (firstIndex < first.Count
            && secondIndex < second.Count)
        {
            if (first[firstIndex]
                    .Intersection(
                        second[secondIndex]) is
                {
                    IsEmpty: false
                } overlap)
            {
                both
                    .Add(
                        overlap);
            }

            if (first[firstIndex].End <= second[secondIndex].End)
            {
                firstIndex++;
            }
            else
            {
                secondIndex++;
            }
        }

        return both;
    }

    /// <summary>The text of every inactive <c>#if</c> branch of <paramref name="tree"/>, in order.</summary>
    public static List<TextSpan> InactiveSpans(
        SyntaxTree tree)
    {
        var root
            = tree
                .GetRoot();

        if (!root
            .ContainsDirectives)
        {
            return [];
        }

        return root
            .DescendantTrivia()
            .Where(
                trivia => trivia
                    .IsKind(
                        SyntaxKind.DisabledTextTrivia))
            .Select(
                trivia => trivia
                    .Span)
            .ToList();
    }
}

/// <summary>
/// The references code compiled nowhere could make: the identifiers in it that could name a
/// member or a type to construct, and the shapes that call a member without naming it. An
/// identifier a dot (or <c>::</c>) follows is left out: it is a namespace, a type, an alias or
/// a value, never a method (a method group has no members) nor the type a <c>new</c> or an
/// attribute constructs. So is a call that passes nothing (<c>M()</c>, <c>new T()</c>): it
/// binds alike whatever the order of the parameters. An attribute names its class without the
/// Attribute suffix, so every identifier also counts with the suffix. A <c>typeof</c> hands its
/// type to code that can call any member by reflection (ReorderPlanner.InspectTypeOf), and so
/// may a call's explicit type argument (ReorderPlanner.InspectReflectedTypeArguments, which
/// binds to see whether the generic reflects; unbound code cannot ask), so a type either names
/// reaches every method, constructor and indexer of a type so named.
/// </summary>
internal sealed class UncompiledReferences
{
    // `new(…)`, `: base(…)` or `: this(…)`: a constructor call that names no type.
    private bool _constructsWithoutName;

    // `{`: a collection initializer (an Add method).
    private bool _hasBrace;

    // `[`: an element access (an indexer) or a collection expression (an Add method or a
    // collection builder).
    private bool _hasBracket;

    private readonly HashSet<string> _names
        = new(
            StringComparer.Ordinal);

    // The types code compiled nowhere may hand to reflection: the type each `typeof(…)` names,
    // its last identifier outside a type argument list (`typeof(N.Outer.Inner)` is Inner,
    // `typeof(Box<Item>)` is Box), and every type a call's explicit type arguments name
    // (`app.UseMiddleware<Gate>()`), since whether that generic reflects over them cannot be
    // asked without binding.
    private readonly HashSet<string> _reflectedTypeNames
        = new(
            StringComparer.Ordinal);

    /// <summary>
    /// True when code compiled nowhere could call <paramref name="member"/>, a family's
    /// representative: by its name, or by a shape that names no member. Anything else this
    /// cannot tell about counts as reachable.
    /// </summary>
    public bool CouldReach(
        ISymbol member)
        => member switch
        {
            IMethodSymbol
            {
                MethodKind: MethodKind.Constructor
            } constructor => _constructsWithoutName
                || _names
                    .Contains(
                        constructor
                            .ContainingType
                            .Name)
                || IsNamedForReflection(
                    constructor),
            IMethodSymbol method => CouldReachMethod(
                method),
            IPropertySymbol
            {
                IsIndexer: true
            } indexer => _hasBracket
                || IsNamedForReflection(
                    indexer),
            _ => true,
        };

    // By its name; by a collection initializer or expression, which call Add or a builder
    // with no token naming it; or by reflection over its type.
    private bool CouldReachMethod(
        IMethodSymbol method)
    {
        var name
            = SimpleName(
                method);

        return _names
            .Contains(
                name)
            || CouldBeCalledByCollectionInitializer(
                name)
            || CouldBeCalledByCollectionExpression(
                method)
            || IsNamedForReflection(
                method);
    }

    // A method's name as a call spells it: an explicit interface implementation goes by
    // the member it implements.
    private static string SimpleName(
        IMethodSymbol method)
        => method
            .ExplicitInterfaceImplementations
            .FirstOrDefault()
            ?.Name
            ?? method
                .Name;

    // `{ a, b }` and `[a, b]` call Add with no token naming it.
    private bool CouldBeCalledByCollectionInitializer(
        string simpleName)
        => (_hasBrace
            || _hasBracket)
            && simpleName == ReorderCandidateNames.CollectionAddMethodName;

    // `[a, b]` calls a collection builder's method with no token naming it.
    private bool CouldBeCalledByCollectionExpression(
        IMethodSymbol method)
        => _hasBracket
            && ReorderCandidateNames
                .IsCollectionBuilderShaped(
                    method);

    private bool IsNamedForReflection(
        ISymbol member)
        => member
            .ContainingType is { } containingType
            && _reflectedTypeNames
                .Contains(
                    containingType
                        .Name);

    /// <summary>
    /// Adds the targets of every alias an uncompiled identifier names, until no alias adds a
    /// name (an alias in a namespace may name an outer one).
    /// </summary>
    public void NameAliasTargets(
        Dictionary<string, HashSet<string>> aliasTargets)
    {
        var added
            = true;

        while (added)
        {
            added
                = false;

            foreach (var (alias, targets) in aliasTargets)
            {
                if (_names
                    .Contains(
                        alias)
                    && !_names
                        .IsSupersetOf(
                            targets))
                {
                    _names
                        .UnionWith(
                            targets);

                    added
                        = true;
                }

                if (_reflectedTypeNames
                    .Contains(
                        alias)
                    && !_reflectedTypeNames
                        .IsSupersetOf(
                            targets))
                {
                    _reflectedTypeNames
                        .UnionWith(
                            targets);

                    added
                        = true;
                }
            }
        }
    }

    /// <summary>Reads one stretch of uncompiled source text.</summary>
    public void Read(
        string text)
    {
        var tokens
            = SyntaxFactory
                .ParseTokens(
                    text)
                .ToArray();

        for (
            var index = 0;
            index < tokens.Length;
            index++)
        {
            var previous
                = index > 0
                    ? tokens[index - 1]
                        .Kind()
                    : SyntaxKind.None;

            switch (tokens[index]
                .Kind())
            {
                case SyntaxKind.IdentifierToken
                    when !IsQualifier(
                        index,
                        tokens)
                        && !OpensAnEmptyCall(
                            index + 1,
                            tokens):
                {
                    _names
                        .Add(
                            tokens[index]
                                .ValueText);

                    _names
                        .Add(
                            tokens[index].ValueText + "Attribute");

                    break;
                }
                case SyntaxKind.OpenParenToken
                    when (previous is SyntaxKind.NewKeyword
                        or SyntaxKind.BaseKeyword
                        or SyntaxKind.ThisKeyword)
                        && !OpensAnEmptyCall(
                            index,
                            tokens):
                {
                    _constructsWithoutName
                        = true;

                    break;
                }
                case SyntaxKind.OpenBracketToken:
                {
                    _hasBracket
                        = true;

                    break;
                }
                case SyntaxKind.OpenBraceToken:
                {
                    _hasBrace
                        = true;

                    break;
                }
                case SyntaxKind.TypeOfKeyword
                    when TypeOfName(
                        index,
                        tokens) is { } typeOfName:
                {
                    _reflectedTypeNames
                        .Add(
                            typeOfName);

                    break;
                }
                case SyntaxKind.LessThanToken
                    when previous is SyntaxKind.IdentifierToken
                        && CallTypeArgumentNames(
                            index,
                            tokens) is { } typeArgumentNames:
                {
                    _reflectedTypeNames
                        .UnionWith(
                            typeArgumentNames);

                    break;
                }
            }
        }
    }

    // `A.` or `A::`: the identifier qualifies what follows it.
    private static bool IsQualifier(
        int index,
        SyntaxToken[] tokens)
        => NextIs(
            index,
            SyntaxKind.DotToken,
            tokens)
            || NextIs(
                index,
                SyntaxKind.ColonColonToken,
                tokens);

    // `()`: an argument list that passes nothing.
    private static bool OpensAnEmptyCall(
        int index,
        SyntaxToken[] tokens)
        => tokens[index]
            .IsKind(
                SyntaxKind.OpenParenToken)
            && NextIs(
                index,
                SyntaxKind.CloseParenToken,
                tokens);

    // The type a `typeof` at index names, or null for a keyword type (`typeof(int)`) or text
    // that ends first.
    private static string? TypeOfName(
        int index,
        SyntaxToken[] tokens)
    {
        if (index + 1
            >= tokens
                .Length
            || !tokens[index + 1]
                .IsKind(
                    SyntaxKind.OpenParenToken))
        {
            return null;
        }

        string? name
            = null;

        var parentheses
            = 1;

        var angles
            = 0;

        for (
            var next
                = index + 2;
            next < tokens.Length;
            next++)
        {
            switch (tokens[next]
                .Kind())
            {
                case SyntaxKind.OpenParenToken:
                {
                    parentheses++;

                    break;
                }
                case SyntaxKind.CloseParenToken when --parentheses == 0:
                {
                    return name;
                }
                case SyntaxKind.LessThanToken:
                {
                    angles++;

                    break;
                }
                case SyntaxKind.GreaterThanToken:
                {
                    angles--;

                    break;
                }
                case SyntaxKind.IdentifierToken when angles == 0:
                {
                    name
                        = tokens[next]
                            .ValueText;

                    break;
                }
            }
        }

        return null;
    }

    // The names in the type argument list that opens at index when it belongs to a call
    // (`Use<Gate, Options>(…)`), or null when the `<` is not one: the list must hold only what a
    // type can spell and close right before a `(`.
    private static List<string>? CallTypeArgumentNames(
        int index,
        SyntaxToken[] tokens)
    {
        List<string> names
            = [];

        var angles
            = 1;

        var parentheses
            = 0;

        for (
            var next
                = index + 1;
            next < tokens.Length;
            next++)
        {
            switch (tokens[next]
                .Kind())
            {
                case SyntaxKind.IdentifierToken:
                {
                    names
                        .Add(
                            tokens[next]
                                .ValueText);

                    break;
                }
                case SyntaxKind.LessThanToken:
                {
                    angles++;

                    break;
                }
                case SyntaxKind.GreaterThanToken when --angles == 0:
                {
                    return NextIs(
                        next,
                        SyntaxKind.OpenParenToken,
                        tokens)
                        && parentheses == 0
                        ? names
                        : null;
                }
                case SyntaxKind.GreaterThanToken:
                case SyntaxKind.DotToken:
                case SyntaxKind.CommaToken:
                case SyntaxKind.ColonColonToken:
                case SyntaxKind.QuestionToken:
                case SyntaxKind.AsteriskToken:
                case SyntaxKind.OpenBracketToken:
                case SyntaxKind.CloseBracketToken:
                {
                    break;
                }
                case SyntaxKind.OpenParenToken:
                {
                    parentheses++;

                    break;
                }
                case SyntaxKind.CloseParenToken when parentheses > 0:
                {
                    parentheses--;

                    break;
                }
                default:
                {
                    if (!SyntaxFacts
                        .IsPredefinedType(
                            tokens[next]
                                .Kind()))
                    {
                        return null;
                    }

                    break;
                }
            }
        }

        return null;
    }

    private static bool NextIs(
        int index,
        SyntaxKind kind,
        SyntaxToken[] tokens)
        => index + 1
            < tokens
                .Length
            && tokens[index + 1]
                .IsKind(
                    kind);
}
