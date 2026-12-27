using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Workspace;

/// <summary>
/// The references a Razor view could make to the project's code, by the shape they are written
/// in: a view is markup, sentences and scripts around its C#, so a name alone says nothing
/// (<c>Create</c> is the word on a button).
/// <list type="bullet">
///   <item>A member counts when its name follows a dot, called with a number of arguments it
///   takes or handed on; without a dot only when a view can have it in scope, from its own base
///   class or a <c>using static</c>.</item>
///   <item>A constructor counts behind a <c>new</c> or in an attribute.</item>
///   <item>Nothing counts in a <c>nameof</c>, in a call that passes nothing or names every
///   argument, or where the project has a constant or a property of that name in a type so
///   called.</item>
///   <item>Nor does a member of an assembly the view's project does not reference.</item>
/// </list>
/// Where the text leaves a doubt, the member counts.
/// </summary>
internal sealed class ViewReferences
{
    // What the view's project can call; null when that is not known.
    private readonly IReadOnlySet<string>? _assemblies;

    // What the view names without a dot, which only a member it has in scope can be.
    private readonly Dictionary<string, List<Use>> _bare
        = new(StringComparer.Ordinal);

    private readonly Dictionary<string, List<Use>> _constructed
        = new(StringComparer.Ordinal);

    // `new(…)`: a constructor call that names no type.
    private bool _constructsWithoutName;

    private bool _hasBracket;

    // `new X { { a, b }, … }`: a collection initializer that hands Add more than one argument.
    // A script's `[{ … }, { … }]` opens no brace behind a brace.
    private bool _hasElementLists;

    private readonly Dictionary<string, List<Use>> _members
        = new(StringComparer.Ordinal);

    private readonly string _text
        = "";

    private readonly CSharpCompilation[] _projects;

    // The text could not be read, so nothing about it can be told.
    private readonly bool _reachesEverything;

    private IReadOnlySet<string> _openStaticTypes
        = new HashSet<string>(StringComparer.Ordinal);

    // The types a `typeof(…)` or a call's type arguments name, whose members code can reach by
    // reflection (UncompiledReferences).
    private readonly HashSet<string> _reflectedTypeNames
        = new(StringComparer.Ordinal);

    private readonly HashSet<string> _staticUsings
        = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads <paramref name="text"/>, a view's text, null when it cannot be read.
    /// <paramref name="assemblies"/> are what the view's project can call, by name, null when
    /// that is not known; <paramref name="projects"/> the compilations csf has.
    /// </summary>
    public ViewReferences(
        IReadOnlySet<string>? assemblies,
        IEnumerable<CSharpCompilation> projects,
        string? text)
    {
        _assemblies
            = assemblies;

        _projects
            = projects.ToArray();

        if (text is null)
        {
            _reachesEverything
                = true;

            return;
        }

        _text
            = text;

        var (code,
             positions)
            = AsCode(text);

        Read(
            positions,
            SyntaxFactory.ParseTokens(code)
                .ToArray());
    }

    /// <summary>The types the view opens with <c>using static</c>.</summary>
    public IReadOnlySet<string> StaticUsings
        => _staticUsings;

    /// <summary>
    /// True when the view could call <paramref name="member"/>: its project references the
    /// member's assembly, and the view names it.
    /// </summary>
    public bool CouldReach(
        ISymbol member)
        => (_assemblies?.Contains(
            member.ContainingAssembly?.Name
                ?? "")
            ?? true)
        && !IsPrivateElsewhere(member)
        && (_reachesEverything
            || Names(member));

    // A private member is the view's to call only when the view is part of its type.
    private static bool IsPrivateElsewhere(
        ISymbol member)
        => member.DeclaredAccessibility == Accessibility.Private
        && member is not IMethodSymbol
        {
            ExplicitInterfaceImplementations.Length: > 0,
        }
        && !IsPartial(member.ContainingType);

    private bool Names(
        ISymbol member)
        => _reflectedTypeNames.Contains(
            member.ContainingType?.Name
                ?? "")
        || member switch
        {
            IMethodSymbol
            {
                MethodKind: MethodKind.Constructor,
            } constructor => _constructsWithoutName
                || CouldBind(
                    _constructed,
                    constructor,
                    constructor
                        .ContainingType
                        .Name),
            IMethodSymbol method => CouldReachMethod(
                method,
                UncompiledReferences.SimpleName(method)),
            IPropertySymbol
            {
                IsIndexer: true,
            } => _hasBracket,
            _ => true,
        };

    private bool CouldReachMethod(
        IMethodSymbol method,
        string name)
        => CouldBind(
            _members,
            method,
            name)
        || IsInScope(method.ContainingType)
            && CouldBind(
                _bare,
                method,
                name)
        || name == ReorderCandidateNames.CollectionAddMethodName
            && CouldBeCalledByCollectionInitializer(method)
        || _hasBracket
            && ReorderCandidateNames.IsCollectionBuilderShaped(method);

    // Whether one of the uses of the name could be of this method: a call with a number of
    // arguments its parameters take, or the method handed on.
    private bool CouldBind(
        Dictionary<string, List<Use>> uses,
        IMethodSymbol method,
        string name)
        => uses.TryGetValue(
            name,
            out var ofName)
        && ofName.Any(
            use => use.Arguments is { } arguments
                ? ArgumentCount(arguments) is not { } count
                    || count > 0
                        && (Takes(
                            count,
                            method)
                            || method.IsExtensionMethod
                                && Takes(
                                    count + 1,
                                    method))
                : !IsNoMethod(
                    name,
                    use.Qualifier));

    // How many arguments the list that opens at position of the view passes, zero when every
    // one has its parameter's name and so no order; null when it is no list C# can read, as one
    // that holds markup.
    private int? ArgumentCount(
        int position)
    {
        var list
            = SyntaxFactory.ParseArgumentList(
                _text,
                position,
                consumeFullText: false);

        if (list.ContainsDiagnostics)
        {
            return null;
        }

        return list
            .Arguments
            .All(argument => argument.NameColon is not null)
            ? 0
            : list
                .Arguments
                .Count;
    }

    private static bool Takes(
        int argumentCount,
        IMethodSymbol method)
        => argumentCount
        >= method
            .Parameters
            .Count(
                parameter => !parameter.IsOptional && !parameter.IsParams)
        && (argumentCount
            <= method
                .Parameters
                .Length
            || method.Parameters is
            [
                ..,

                {
                    IsParams: true,
                },
            ]);

    // `Names.Create` where the project's own types say what it is: a type of that name has a
    // constant, a field or a property so called, and none has a method.
    private bool IsNoMethod(
        string name,
        string? qualifier)
    {
        if (qualifier is null)
        {
            return false;
        }

        var members
            = _projects
                .Where(
                    project => _assemblies?.Contains(
                        project
                            .Assembly
                            .Name)
                        ?? true)
                .SelectMany(
                    project => project.GetSymbolsWithName(
                        qualifier,
                        SymbolFilter.Type))
                .OfType<INamedTypeSymbol>()
                .SelectMany(
                    type => BasesOf(type)
                        .Prepend(type))
                .SelectMany(
                    type => type.GetMembers(name))
                .ToList();

        return members.Count > 0
            && members.TrueForAll(member => member is not IMethodSymbol);
    }

    // A type whose members a view can name without a dot: a component or a page, the partial
    // half of one (the view's own half names the base class), one whose base csf cannot see,
    // and a static class some `using static` opens.
    private bool IsInScope(
        INamedTypeSymbol type)
        => _openStaticTypes.Contains(type.Name)
        || IsPartial(type)
        || BasesOf(type)
            .Any(
                baseType => baseType.TypeKind == TypeKind.Error
                    || baseType.Name is "ComponentBase" or "RazorPageBase");

    private static bool IsPartial(
        INamedTypeSymbol type)
        => type
            .DeclaringSyntaxReferences
            .Any(
                reference => reference
                    .GetSyntax() is TypeDeclarationSyntax declaration
                    && declaration
                        .Modifiers
                        .Any(SyntaxKind.PartialKeyword));

    private static IEnumerable<INamedTypeSymbol> BasesOf(
        INamedTypeSymbol type)
    {
        for (var baseType = type.BaseType;
             baseType is not null;
             baseType = baseType.BaseType)
        {
            yield return baseType;
        }
    }

    // `{ a }` and `[a, b]` hand Add one argument, which stays the first parameter's unless every
    // parameter is optional.
    private bool CouldBeCalledByCollectionInitializer(
        IMethodSymbol method)
        => _hasElementLists
        || method
            .Parameters
            .All(parameter => parameter.IsOptional);

    /// <summary>Adds what the aliases the view constructs or reflects over stand for.</summary>
    public void NameAliasTargets(
        Dictionary<string, HashSet<string>> aliasTargets)
    {
        foreach (var (name, uses) in _constructed.ToList())
        {
            HashSet<string> names
                = new(StringComparer.Ordinal)
                {
                    name,
                };

            Follow(
                aliasTargets,
                names);

            names.Remove(name);

            foreach (var target in names)
            {
                foreach (var use in uses)
                {
                    Add(
                        target,
                        use,
                        _constructed);
                }
            }
        }

        Follow(
            aliasTargets,
            _reflectedTypeNames);
    }

    private static void Follow(
        Dictionary<string, HashSet<string>> aliasTargets,
        HashSet<string> names)
    {
        Queue<string> pending
            = new(names);

        while (pending.TryDequeue(out var name))
        {
            foreach (var target in aliasTargets.GetValueOrDefault(name)
                ?? [])
            {
                if (names.Add(target))
                {
                    pending.Enqueue(target);
                }
            }
        }
    }

    private static void Add(
        string name,
        Use use,
        Dictionary<string, List<Use>> uses)
    {
        if (!uses.TryGetValue(
            name,
            out var ofName))
        {
            uses[name]
                = ofName = [];
        }

        ofName.Add(use);
    }

    /// <summary>Sets the static classes whose members the view may name without a dot.</summary>
    public void OpenStaticTypes(
        IReadOnlySet<string> typeNames)
        => _openStaticTypes = typeNames;

    // The view's text for the C# lexer, and where each character of it stands in the view.
    // Markup is no C#: an apostrophe in a sentence would open a character literal, a `//` in an
    // address a comment, a `#` a directive, and each would hide the calls behind it. So a quote
    // becomes a number, which keeps `M("")` a call that passes something, and the others a
    // space; what stands in a string counts as code.
    private static (string Code, int[] Positions) AsCode(
        string text)
    {
        StringBuilder code
            = new(text.Length);

        List<int> positions
            = new(text.Length);

        for (var index = 0;
             index < text.Length;
             index++)
        {
            var written
                = text[index] switch
                {
                    '"' or '\'' => " 0 ",
                    '/'
                        or '#'
                        or '@'
                        or '$'
                        or '\\'
                        or '`' => " ",
                    var character => character.ToString(),
                };

            code.Append(written);

            positions.AddRange(
                Enumerable.Repeat(
                    index,
                    written.Length));
        }

        return (code.ToString(),
                positions.ToArray());
    }

    private void Read(
        int[] positions,
        SyntaxToken[] tokens)
    {
        var constructed
            = false;

        for (var index = 0;
             index < tokens.Length;
             index++)
        {
            switch (tokens[index].Kind())
            {
                case SyntaxKind.IdentifierToken
                    when IsNameOf(
                        index,
                        tokens):
                {
                    index
                        = CloseOf(
                            index + 1,
                            tokens);

                    break;
                }
                case SyntaxKind.IdentifierToken:
                {
                    ReadName(
                        index,
                        positions,
                        tokens);

                    break;
                }
                case SyntaxKind.NewKeyword:
                {
                    constructed
                        = true;

                    _constructsWithoutName
                        |= UncompiledReferences.NextIs(
                            index,
                            SyntaxKind.OpenParenToken,
                            tokens)
                        && !UncompiledReferences.OpensAnEmptyCall(
                            index + 1,
                            tokens);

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
                    _hasElementLists
                        |= constructed
                        && UncompiledReferences.NextIs(
                            index,
                            SyntaxKind.OpenBraceToken,
                            tokens);

                    break;
                }
                case SyntaxKind.TypeOfKeyword
                    when UncompiledReferences.TypeOfName(
                        index,
                        tokens) is { } name:
                {
                    _reflectedTypeNames.Add(name);

                    break;
                }
                case SyntaxKind.LessThanToken
                    when index > 0
                        && tokens[
                            index - 1]
                            .IsKind(SyntaxKind.IdentifierToken)
                        && UncompiledReferences.CallTypeArgumentNames(
                            index,
                            tokens) is { } names:
                {
                    _reflectedTypeNames.UnionWith(names);

                    break;
                }
                case SyntaxKind.StaticKeyword
                    when index > 0
                        && tokens[
                            index - 1]
                            .IsKind(SyntaxKind.UsingKeyword):
                {
                    _staticUsings.Add(
                        LastNameFrom(
                            index + 1,
                            tokens));

                    break;
                }
            }
        }
    }

    private static bool IsNameOf(
        int index,
        SyntaxToken[] tokens)
        => tokens[index].ValueText == "nameof"
        && UncompiledReferences.NextIs(
            index,
            SyntaxKind.OpenParenToken,
            tokens);

    // The index of the parenthesis that closes the one at index. A nameof holds a name and no
    // more: at anything longer the text is read on from the opening one.
    private static int CloseOf(
        int index,
        SyntaxToken[] tokens)
    {
        for (var next = index + 1;
             next < tokens.Length;
             next++)
        {
            if (tokens[next].IsKind(SyntaxKind.CloseParenToken))
            {
                return next;
            }

            if (tokens[next].Kind() is SyntaxKind.OpenParenToken
                or SyntaxKind.OpenBraceToken
                or SyntaxKind.SemicolonToken)
            {
                break;
            }
        }

        return index;
    }

    private void ReadName(
        int index,
        int[] positions,
        SyntaxToken[] tokens)
    {
        var name
            = tokens[index].ValueText;

        var arguments
            = AfterTypeArguments(
                index + 1,
                tokens);

        var isCall
            = arguments < tokens.Length
            && tokens[arguments].IsKind(SyntaxKind.OpenParenToken);

        var isMember
            = index > 0
            && tokens[
                index - 1]
                .IsKind(SyntaxKind.DotToken);

        Use use
            = new(
                isCall
                    ? positions[tokens[arguments].SpanStart]
                    : null,
                isMember
                    && index > 1
                    && tokens[
                        index - 2]
                        .IsKind(SyntaxKind.IdentifierToken)
                    ? tokens[
                        index - 2]
                        .ValueText
                    : null);

        if (isCall
            && UncompiledReferences.OpensAnEmptyCall(
                arguments,
                tokens))
        {
            return;
        }

        if (isCall
            && BeforeQualifiers(
                index,
                tokens) is SyntaxKind.NewKeyword
                or SyntaxKind.OpenBracketToken
                or SyntaxKind.CommaToken)
        {
            Add(
                name,
                use,
                _constructed);

            Add(
                $"{name}Attribute",
                use,
                _constructed);
        }

        Add(
            name,
            use,
            isMember
                ? _members
                : _bare);
    }

    // The index behind a type argument list that opens at index, or index when none does.
    private static int AfterTypeArguments(
        int index,
        SyntaxToken[] tokens)
    {
        if (index >= tokens.Length
            || !tokens[index].IsKind(SyntaxKind.LessThanToken))
        {
            return index;
        }

        var angles
            = 0;

        for (var next = index;
             next < tokens.Length;
             next++)
        {
            angles
                += tokens[next].Kind() switch
                {
                    SyntaxKind.GreaterThanToken => -1,
                    SyntaxKind.LessThanToken => 1,
                    _ => 0,
                };

            if (angles == 0)
            {
                return next + 1;
            }
        }

        return index;
    }

    // The token before `A.B::C.` in front of the name at index.
    private static SyntaxKind BeforeQualifiers(
        int index,
        SyntaxToken[] tokens)
    {
        while (index >= 2
            && tokens[
                index - 1]
                .Kind() is SyntaxKind.DotToken or SyntaxKind.ColonColonToken
            && tokens[
                index - 2]
                .IsKind(SyntaxKind.IdentifierToken))
        {
            index
                -= 2;
        }

        return index > 0
            ? tokens[
                index - 1]
                .Kind()
            : SyntaxKind.None;
    }

    private static string LastNameFrom(
        int index,
        SyntaxToken[] tokens)
    {
        var name
            = "";

        while (index < tokens.Length
            && tokens[index].IsKind(SyntaxKind.IdentifierToken))
        {
            name
                = tokens[index].ValueText;

            if (!UncompiledReferences.NextIs(
                index,
                SyntaxKind.DotToken,
                tokens)
                && !UncompiledReferences.NextIs(
                    index,
                    SyntaxKind.ColonColonToken,
                    tokens))
            {
                break;
            }

            index
                += 2;
        }

        return name;
    }

    // One place a name stands: where in the view the arguments of its call open, null when it is
    // not called, and the name in front of its dot. The arguments are counted when a signature
    // asks: most calls are of names csf does not sort.
    private sealed record Use(
        int? Arguments,
        string? Qualifier);
}
