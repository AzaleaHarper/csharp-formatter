using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Alphabetises name-bound argument lists (spec § 4.12) where the sort cannot change what the
/// code does. A positional argument binds by slot index, so it keeps its slot; the named
/// arguments bind by name and are sorted among the remaining slots. This covers a fully-named
/// call, the named part of a mixed call, the assignments of an object or <c>with</c>
/// initializer, and the named arguments of an attribute.
/// </summary>
/// <remarks>
/// <para>
/// A name binds the same in any order, but the code still runs in the order it is written: the
/// arguments and the initializer values are evaluated in written order, and each initializer
/// assignment and attribute property runs its setter in turn. A list is sorted only when no two
/// items the sort moves past each other can see each other:
/// </para>
/// <list type="bullet">
/// <item>Named arguments: the call binds, so every conversion an argument goes through is known,
/// and no two arguments that swap can matter to each other (<see cref="ArgumentEvaluationOrder"/>).
/// A call to a method one of whose parameters an interpolated string handler reads arguments for
/// keeps its order, since those arguments must come before the handler's (CS8950).</item>
/// <item>An object or <c>with</c> initializer: every target is a field or an auto-property
/// declared in source that no derived type can override, no value is a nested initializer, and
/// no two values that swap can matter to each other. An indexer target (<c>[key] = value</c>)
/// runs code (a dictionary keeps the order it is filled in), so it keeps its order.</item>
/// <item>An attribute: the named constructor arguments are constants and sort among themselves;
/// the property and field settings run setters and sort among themselves only when every target
/// is a field or an auto-property declared in source. They stay after the constructor
/// arguments, as C# requires (CS1016).</item>
/// </list>
/// <para>
/// A list with a comment among its items keeps its order: the sort moves items, and a comment
/// beside or above one would be left beside another (see <see cref="HasCommentAmongItems"/>).
/// </para>
/// <para>
/// The rule assumes what every rewrite of an initializer assumes: no constructor hands out the
/// object it builds before its initializer has run.
/// </para>
/// </remarks>
public sealed class AlphabetizeCallSiteRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public AlphabetizeCallSiteRewriter(
        SemanticModel model)
    {
        ArgumentNullException
            .ThrowIfNull(
                model);

        _model
            = model;
    }

    public override SyntaxNode? VisitArgumentList(
        ArgumentListSyntax node)
    {
        var visited
            = (ArgumentListSyntax)base
                .VisitArgumentList(
                    node)!;

        var order
            = SortedOrder(
                [
                    ..node
                        .Arguments
                        .Select(
                            argument =>
                                argument
                                    .NameColon is { } nameColon
                                    ? SortKey
                                        .Named(
                                            nameColon
                                                .Name
                                                .ToString())
                                    : SortKey.Positional),
                ]);

        if (order is null
            || HasCommentAmongItems(node.Arguments)
            || BoundMethod(node.Parent) is not { } method
            || HandsArgumentsToAnInterpolatedStringHandler(method)
            || ArgumentEvaluationOrder
                .Changes(
                    node.Arguments,
                    _model,
                    SlotsOf(
                        order)))
        {
            return visited;
        }

        return visited
            .WithArguments(
                Reordered(
                    visited.Arguments,
                    order));
    }

    // The method the call binds to, so csf sees its parameters and every conversion an argument
    // goes through on its way to one; null when it binds to nothing.
    private IMethodSymbol? BoundMethod(
        SyntaxNode? call)
        => call is ExpressionSyntax
            or ConstructorInitializerSyntax
            or PrimaryConstructorBaseTypeSyntax
            ? _model.GetSymbolInfo(call).Symbol as IMethodSymbol
            : null;

    // A method one of whose parameters an interpolated string handler reads arguments for:
    // `Write(int zone, [InterpolatedStringHandlerArgument("zone")] ZoneHandler message)`. C#
    // requires each argument the handler reads to be written before the handler's own (CS8950),
    // so `Write(zone: 7, message: $"at {2}")` keeps its order.
    private static bool HandsArgumentsToAnInterpolatedStringHandler(
        IMethodSymbol method)
        => method
            .Parameters
            .Any(
                parameter =>
                    parameter
                        .GetAttributes()
                        .Any(
                            attribute =>
                                attribute
                                    .AttributeClass
                                    ?.Name
                                    == "InterpolatedStringHandlerArgumentAttribute"));

    public override SyntaxNode? VisitAttributeArgumentList(
        AttributeArgumentListSyntax node)
    {
        var visited
            = (AttributeArgumentListSyntax)base
                .VisitAttributeArgumentList(
                    node)!;

        var settersSort
            = node
                .Arguments
                .Where(argument => argument.NameEquals is not null)
                .All(
                    argument =>
                        IsPlainStorage(
                            _model
                                .GetSymbolInfo(
                                    argument.NameEquals!.Name)
                                .Symbol));

        var order
            = SortedOrder(
                [
                    ..node
                        .Arguments
                        .Select(
                            argument =>
                                AttributeArgumentKey(
                                    argument,
                                    settersSort)),
                ]);

        if (order is null
            || HasCommentAmongItems(node.Arguments))
        {
            return visited;
        }

        return visited
            .WithArguments(
                Reordered(
                    visited.Arguments,
                    order));
    }

    // An attribute argument's sort key: a named constructor argument (`name: value`) sorts with
    // the others, a property or field setting (`Name = value`) with the others when their
    // setters run no code, and a positional argument keeps its slot.
    private static SortKey AttributeArgumentKey(
        AttributeArgumentSyntax argument,
        bool settersSort)
    {
        if (argument
                .NameColon is { } nameColon)
        {
            return SortKey
                .Named(
                    nameColon
                        .Name
                        .ToString());
        }

        if (argument
                .NameEquals is { } nameEquals)
        {
            return settersSort
                ? SortKey
                    .Named(
                        nameEquals
                            .Name
                            .ToString(),
                        group: 1)
                : SortKey.Pinned;
        }

        return SortKey.Positional;
    }

    public override SyntaxNode? VisitInitializerExpression(
        InitializerExpressionSyntax node)
    {
        var visited
            = (InitializerExpressionSyntax)base
                .VisitInitializerExpression(
                    node)!;

        if (!node
                .IsKind(
                    SyntaxKind.ObjectInitializerExpression)
            && !node
                .IsKind(
                    SyntaxKind.WithInitializerExpression))
        {
            return visited;
        }

        AssignmentExpressionSyntax[] assignments =
        [
            ..node
                .Expressions
                .OfType<AssignmentExpressionSyntax>(),
        ];

        if (assignments.Length != node.Expressions.Count)
        {
            return visited;
        }

        // An initializer whose entries straddle a conditional directive (e.g. a
        // `#if !NETSTANDARD2_0` block of map entries) must not be reordered, or an
        // entry is hoisted out of its guard and compiled unconditionally (CS0246).
        if (ConditionalDirectives.Spans(node))
        {
            return visited;
        }

        var order
            = SortedOrder(
                [
                    ..assignments
                        .Select(
                            assignment =>
                                SortKey
                                    .Named(
                                        assignment
                                            .Left
                                            .ToString())),
                ]);

        if (order is null
            || HasCommentAmongItems(node.Expressions)
            || !assignments
                .All(
                    IsPlainMemberAssignment)
            || ArgumentEvaluationOrder
                .Changes(
                    [
                        ..assignments
                            .Select(assignment => assignment.Right),
                    ],
                    _model,
                    SlotsOf(
                        order)))
        {
            return visited;
        }

        return visited
            .WithExpressions(
                Reordered(
                    visited.Expressions,
                    order));
    }

    /// <summary>
    /// The new order of a list's elements, as the old index that each slot takes, or
    /// <c>null</c> when nothing moves. The named elements of each group sort among the slots of
    /// that group; a positional or a pinned element keeps its slot. Nothing moves when a
    /// positional element follows a named one (see <see cref="PositionalFollowsNamed"/>).
    /// </summary>
    private static int[]? SortedOrder(
        IReadOnlyList<SortKey> keys)
    {
        if (PositionalFollowsNamed(keys))
        {
            return null;
        }

        int[] order =
        [
            ..Enumerable
                .Range(
                    0,
                    keys.Count),
        ];

        foreach (var group in keys
                .Where(key => key.Name is not null)
                .Select(key => key.Group)
                .Distinct())
        {
            int[] slots =
            [
                ..Enumerable
                    .Range(
                        0,
                        keys.Count)
                    .Where(
                        slot =>
                            keys[slot]
                                .Name is not null
                            && keys[slot].Group == group),
            ];

            int[] sorted =
            [
                ..slots
                    .OrderBy(
                        slot => keys[slot].Name,
                        StringComparer.Ordinal),
            ];

            for (
                var index = 0;
                index < slots.Length;
                index++)
            {
                order[slots[index]]
                    = sorted[index];
            }
        }

        return order
            .Where((oldIndex, slot) => oldIndex != slot)
            .Any()
            ? order
            : null;
    }

    // A positional argument that FOLLOWS a named one is legal only because every named
    // argument before it sits in its natural position; binding by slot still lands it on
    // the right parameter. Sorting the named args destroys that in-position property, so
    // the trailing positional ends up after an out-of-position named argument — CS8323.
    // When any positional follows a named element, the list is left untouched.
    private static bool PositionalFollowsNamed(
        IReadOnlyList<SortKey> keys)
    {
        var seenNamed
            = false;

        foreach (var key in keys)
        {
            if (key.IsNamed)
            {
                seenNamed
                    = true;

                continue;
            }

            if (seenNamed)
            {
                return true;
            }
        }

        return false;
    }

    // A comment among a list's items (above the first, between two, after one) may speak of the item
    // beside it or of the order itself, as a heading over a group does; after the last item on its
    // line it speaks of that item when the items take more than one line. The sort moves the items
    // and leaves such comments where they are, beside another item, so a list with one keeps its
    // order. A comment inside an item moves with it.
    private static bool HasCommentAmongItems<TNode>(
        SeparatedSyntaxList<TNode> items)
        where TNode : SyntaxNode
    {
        if (items.Count == 0)
        {
            return false;
        }

        var first
            = items[0]
                .GetFirstToken();

        var last
            = items[^1]
                .GetLastToken();

        for (
            var token = first;
            ;
            token = token.GetNextToken())
        {
            if (token
                .LeadingTrivia
                .Concat(
                    token.TrailingTrivia)
                .Any(
                    trivia =>
                        CommentTrivia
                            .IsPlain(
                                trivia)
                        && !items
                            .Any(
                                item =>
                                    item
                                        .Span
                                        .Contains(
                                            trivia.Span))))
            {
                return true;
            }

            if (token == last)
            {
                break;
            }
        }

        var lines
            = last
                .SyntaxTree!
                .GetText()
                .Lines;

        var lastLine
            = lines
                .GetLineFromPosition(
                    last
                        .Span
                        .End)
                .LineNumber;

        if (lines.GetLineFromPosition(first.SpanStart).LineNumber == lastLine)
        {
            return false;
        }

        for (
            var token
                = last
                    .GetNextToken();
            token.RawKind != 0
                && lines
                    .GetLineFromPosition(
                        token.SpanStart)
                    .LineNumber
                    == lastLine;
            token = token.GetNextToken())
        {
            if (token
                .LeadingTrivia
                .Concat(
                    token.TrailingTrivia)
                .Any(
                    CommentTrivia.IsPlain))
            {
                return true;
            }
        }

        return false;
    }

    // `Name = value` where the name is a field or auto-property and the value is not a
    // nested initializer: an element a reorder may move.
    private bool IsPlainMemberAssignment(
        AssignmentExpressionSyntax assignment)
        => assignment.Left is IdentifierNameSyntax
            && assignment
                .Right is not InitializerExpressionSyntax
            && IsPlainStorage(
                _model
                    .GetSymbolInfo(
                        assignment.Left)
                    .Symbol);

    // A field, or an auto-property declared in source: assigning it runs no code. A virtual,
    // abstract or overriding property does not count, even when it is an auto-property: an
    // override can run code, and `with` on a base reference runs the derived type's accessor.
    // Nor does a declaration with a conditional directive in it or before it: under other
    // symbols (another target framework) the member can be a property with code.
    private static bool IsPlainStorage(
        ISymbol? symbol)
        => symbol switch
        {
            IFieldSymbol field =>
                field
                    .DeclaringSyntaxReferences
                    .All(
                        reference =>
                            reference
                                .GetSyntax()
                                .FirstAncestorOrSelf<FieldDeclarationSyntax>() is not { } declaration
                            || !HasConditionalDirective(
                                declaration)),
            IPropertySymbol
            {
                IsAbstract: false,
                IsExtern: false,
                IsIndexer: false,
                IsOverride: false,
                IsVirtual: false,
                DeclaringSyntaxReferences.Length: > 0,
            } property =>
                property
                    .DeclaringSyntaxReferences
                    .All(
                        reference =>
                            IsAutoPropertyDeclaration(
                                reference.GetSyntax())),
            _ => false,
        };

    // An accessor list whose accessors have no body, or a record's positional parameter, which
    // declares such a property.
    private static bool IsAutoPropertyDeclaration(
        SyntaxNode declaration)
        => declaration switch
        {
            PropertyDeclarationSyntax
            {
                ExpressionBody: null,
                AccessorList: { } accessorList,
            } property =>
                !HasConditionalDirective(
                    property)
                && accessorList
                    .Accessors
                    .All(
                        accessor =>
                            accessor is
                            {
                                Body: null,
                                ExpressionBody: null,
                            }),
            ParameterSyntax parameter => !HasConditionalDirective(
                parameter),
            _ => false,
        };

    private static bool HasConditionalDirective(
        SyntaxNode declaration)
        => declaration
            .ContainsDirectives
            && ConditionalDirectives
                .Spans(
                    declaration);

    // Where each element of the old list goes: the inverse of an order.
    private static int[] SlotsOf(
        int[] order)
    {
        var slots
            = new int[order.Length];

        for (
            var slot = 0;
            slot < order.Length;
            slot++)
        {
            slots[order[slot]]
                = slot;
        }

        return slots;
    }

    // Keep every separator (and its trivia) at its original slot; move only the element
    // nodes. Even slots are nodes, odd slots are separators.
    private static SeparatedSyntaxList<T> Reordered<T>(
        SeparatedSyntaxList<T> elements,
        int[] order)
        where T : SyntaxNode
    {
        var syntaxNodeOrTokenList
            = elements
                .GetWithSeparators();

        List<SyntaxNodeOrToken> rebuilt
            = new(
                syntaxNodeOrTokenList.Count);

        for (
            int slot = 0;
            slot < syntaxNodeOrTokenList.Count;
            slot++)
        {
            rebuilt
                .Add(
                    slot % 2
                        == 0
                        ? elements[order[slot / 2]]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory
            .SeparatedList<T>(
                rebuilt);
    }

    // How an element sorts: by its name within its group, or not at all. A positional element
    // binds by slot; a pinned element is named but keeps its slot.
    private readonly record struct SortKey(
        string? Name,
        int Group,
        bool IsNamed)
    {
        public static SortKey Pinned
            => new(
                Group: 0,
                IsNamed: true,
                Name: null);

        public static SortKey Positional
            => new(
                Group: 0,
                IsNamed: false,
                Name: null);

        public static SortKey Named(
            string name,
            int group = 0)
            => new(
                Group: group,
                IsNamed: true,
                Name: name);
    }
}
