using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Sorts named arguments, the assignments of an object or <c>with</c> initializer and the named
/// arguments of an attribute by name where that cannot change what the code runs (spec § 12).
/// A positional argument binds by slot and keeps it.
/// </summary>
/// <remarks>
/// <para>
/// A name binds the same in any order, but arguments and initializer values still run in the
/// order written, and each initializer assignment and attribute property runs its setter in
/// turn, so a list sorts only when no two items that pass each other can matter to each other
/// (<see cref="ArgumentEvaluationOrder"/>). A call must bind, so every conversion is known; a
/// method whose interpolated string handler reads other arguments keeps its order, since C#
/// requires those before the handler's (CS8950). An initializer sorts only when every target is
/// a field or auto-property declared in source that no derived type can override and no value
/// is a nested initializer; an indexer target runs code, so it stays. An attribute's property
/// settings sort among themselves after the constructor arguments, as C# requires (CS1016).
/// </para>
/// <para>
/// A list with a comment among its items keeps its order, since the sort would leave the
/// comment beside another item. The rule assumes, as every initializer rewrite does, that no
/// constructor hands out the object it builds before its initializer has run.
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
                            argument => argument
                                .NameColon is { } nameColon
                                ? SortKey
                                    .Named(
                                        nameColon
                                            .Name
                                            .ToString())
                                : SortKey.Positional),
                ]);

        if (order is null
            || HasCommentAmongItems(
                node
                    .Arguments)
            || BoundMethod(
                node
                    .Parent) is not { } method
            || HandsArgumentsToAnInterpolatedStringHandler(
                method)
            || ArgumentEvaluationOrder
                .Changes(
                    node
                        .Arguments,
                    _model,
                    SlotsOf(
                        order)))
        {
            return visited;
        }

        return visited
            .WithArguments(
                Reordered(
                    visited
                        .Arguments,
                    order));
    }

    private IMethodSymbol? BoundMethod(
        SyntaxNode? call)
        => call is ExpressionSyntax
            or ConstructorInitializerSyntax
            or PrimaryConstructorBaseTypeSyntax
            ? _model.GetSymbolInfo(call).Symbol as IMethodSymbol
            : null;

    // C# requires each argument the handler reads to be written before the handler's own
    // (CS8950).
    private static bool HandsArgumentsToAnInterpolatedStringHandler(
        IMethodSymbol method)
        => method
            .Parameters
            .Any(
                parameter => parameter
                    .GetAttributes()
                    .Any(
                        attribute => attribute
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
                .Where(
                    argument => argument
                        .NameEquals is not null)
                .All(
                    argument => IsPlainStorage(
                        _model
                            .GetSymbolInfo(
                                argument
                                    .NameEquals!
                                    .Name)
                            .Symbol));

        var order
            = SortedOrder(
                [
                    ..node
                        .Arguments
                        .Select(
                            argument => AttributeArgumentKey(
                                argument,
                                settersSort)),
                ]);

        if (order is null
            || HasCommentAmongItems(
                node
                    .Arguments))
        {
            return visited;
        }

        return visited
            .WithArguments(
                Reordered(
                    visited
                        .Arguments,
                    order));
    }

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

        // Reordering entries that straddle a conditional directive would hoist one out of its
        // guard and compile it unconditionally (CS0246).
        if (ConditionalDirectives
            .Spans(
                node))
        {
            return visited;
        }

        var order
            = SortedOrder(
                [
                    ..assignments
                        .Select(
                            assignment => SortKey
                                .Named(
                                    assignment
                                        .Left
                                        .ToString())),
                ]);

        if (order is null
            || HasCommentAmongItems(
                node
                    .Expressions)
            || !assignments
                .All(
                    IsPlainMemberAssignment)
            || ArgumentEvaluationOrder
                .Changes(
                    [
                        ..assignments
                            .Select(
                                assignment => assignment
                                    .Right),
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
                    visited
                        .Expressions,
                    order));
    }

    // The old index each slot takes, or null when nothing moves.
    private static int[]? SortedOrder(
        IReadOnlyList<SortKey> keys)
    {
        if (PositionalFollowsNamed(
            keys))
        {
            return null;
        }

        int[] order =
        [
            ..Enumerable
                .Range(
                    0,
                    keys
                        .Count),
        ];

        foreach (var group in keys
            .Where(
                key => key
                    .Name is not null)
            .Select(
                key => key
                    .Group)
            .Distinct())
        {
            int[] slots =
            [
                ..Enumerable
                    .Range(
                        0,
                        keys
                            .Count)
                    .Where(
                        slot => keys[slot]
                            .Name is not null
                            && keys[slot].Group == group),
            ];

            int[] sorted =
            [
                ..slots
                    .OrderBy(
                        slot => keys[slot]
                            .Name,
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
            .Where(
                (oldIndex, slot) => oldIndex != slot)
            .Any()
            ? order
            : null;
    }

    // A positional argument after a named one is legal only while every named argument before it
    // sits in its own position; sorting them would leave it after an out-of-position name
    // (CS8323).
    private static bool PositionalFollowsNamed(
        IReadOnlyList<SortKey> keys)
    {
        var seenNamed
            = false;

        foreach (var key in keys)
        {
            if (key
                .IsNamed)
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

    // A comment among the items may speak of the item beside it or of the order itself, and the
    // sort would leave it beside another item; a comment inside an item moves with it. One after
    // the last item on its line speaks of that item only when the items take more than one line.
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
                    token
                        .TrailingTrivia)
                .Any(
                    trivia => CommentTrivia
                        .IsPlain(
                            trivia)
                        && !items
                            .Any(
                                item => item
                                    .Span
                                    .Contains(
                                        trivia
                                            .Span))))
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
                        token
                            .SpanStart)
                    .LineNumber
                    == lastLine;
            token = token.GetNextToken())
        {
            if (token
                .LeadingTrivia
                .Concat(
                    token
                        .TrailingTrivia)
                .Any(
                    CommentTrivia.IsPlain))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsPlainMemberAssignment(
        AssignmentExpressionSyntax assignment)
        => assignment.Left is IdentifierNameSyntax
            && assignment
                .Right is not InitializerExpressionSyntax
            && IsPlainStorage(
                _model
                    .GetSymbolInfo(
                        assignment
                            .Left)
                    .Symbol);

    // An override of an auto-property can run code, and `with` on a base reference runs the
    // derived type's accessor; a declaration with a conditional directive in or before it can be
    // a property with code under another framework's symbols.
    private static bool IsPlainStorage(
        ISymbol? symbol)
        => symbol switch
        {
            IFieldSymbol field => field
                .DeclaringSyntaxReferences
                .All(
                    reference => reference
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
            } property => property
                .DeclaringSyntaxReferences
                .All(
                    reference => IsAutoPropertyDeclaration(
                        reference
                            .GetSyntax())),
            _ => false,
        };

    private static bool IsAutoPropertyDeclaration(
        SyntaxNode declaration)
        => declaration switch
        {
            PropertyDeclarationSyntax
            {
                ExpressionBody: null,
                AccessorList: { } accessorList,
            } property => !HasConditionalDirective(
                property)
                && accessorList
                    .Accessors
                    .All(
                        accessor => accessor is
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

    // Even slots are nodes, odd slots are separators; a separator's trivia stays with its slot.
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
                syntaxNodeOrTokenList
                    .Count);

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

    // A positional element binds by slot; a pinned element is named but keeps its slot.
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
