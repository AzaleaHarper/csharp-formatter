using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Alphabetises name-bound argument lists (spec § 4.12). A positional argument binds
/// by slot index, so it is pinned to its original slot; the named arguments — which
/// bind by name and are order-independent — are sorted alphabetically among the
/// remaining slots. This covers a fully-named call, the named portion of a mixed
/// positional+named call, object / <c>with</c> initializer assignments, and the
/// named/property-initialiser arguments of an attribute argument list.
/// </summary>
public sealed class AlphabetizeCallSiteRewriter
    : CSharpSyntaxRewriter
{
    // An attribute argument's sort key: a property-initialiser name (`Name = value`),
    // a named constructor argument (`name: value`), or null for a positional argument.
    private static string? AttributeArgumentKey(
        AttributeArgumentSyntax argument)
        => argument
            .NameEquals
            ?.Name
            .ToString()
            ?? argument
                .NameColon
                ?.Name
                .ToString();

    // An object / `with` initializer is always a name = value assignment; its key is
    // the assignment target. No positional form exists, so every element sorts.
    private static string InitializerKey(
        ExpressionSyntax expression)
        => ((AssignmentExpressionSyntax)expression)
            .Left
            .ToString();

    // A positional argument that FOLLOWS a named one is legal only because every named
    // argument before it sits in its natural position; binding by slot still lands it on
    // the right parameter. Sorting the named args destroys that in-position property, so
    // the trailing positional ends up after an out-of-position named argument — CS8323.
    // When any positional follows a named element, the list is left untouched.
    private static bool PositionalFollowsNamed<T>(
        Func<T, string?> keyOf,
        T[] nodes)
        where T : SyntaxNode
    {
        var seenNamed
            = false;

        foreach (T node in nodes)
        {
            if (keyOf(
                    node) is not null)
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

    /// <summary>
    /// Sorts the name-bound elements of <paramref name="elements"/> while pinning every
    /// positional element to its original slot. <paramref name="keyOf"/> returns the
    /// sort key of a name-bound element, or <c>null</c> for a positional one. A
    /// positional element binds by slot index, so leaving it in place keeps binding
    /// intact; the named elements bind by name and are reordered freely. The list is
    /// left untouched when a positional element follows a named one (see
    /// <see cref="PositionalFollowsNamed"/>).
    /// </summary>
    private static SeparatedSyntaxList<T> SortNamedAroundPositionals<T>(
        SeparatedSyntaxList<T> elements,
        Func<T, string?> keyOf)
        where T : SyntaxNode
    {
        T[] nodes =
        [
            ..elements
        ];

        if (PositionalFollowsNamed(keyOf, nodes))
        {
            return elements;
        }

        List<int> namedSlots
            = new();

        for (
            int index = 0;
            index < nodes.Length;
            index++)
        {
            if (keyOf(
                    nodes[index]) is not null)
            {
                namedSlots
                    .Add(
                        index);
            }
        }

        if (namedSlots.Count < 2)
        {
            return elements;
        }

        var sortedNamed
            = namedSlots
                .Select(slot => nodes[slot])
                .OrderBy(
                    keyOf,
                    StringComparer.Ordinal)
                .ToArray();

        var reordered
            = (T[])nodes
                .Clone();

        for (
            int order = 0;
            order < namedSlots.Count;
            order++)
        {
            reordered[namedSlots[order]]
                = sortedNamed[order];
        }

        // Keep every separator (and its trivia) at its original slot; swap only
        // the element nodes. Even slots are nodes, odd slots are separators.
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
                        ? reordered[slot / 2]
                        : syntaxNodeOrTokenList[slot]);
        }

        return SyntaxFactory.SeparatedList<T>(
            rebuilt);
    }

    public override SyntaxNode? VisitArgumentList(
        ArgumentListSyntax node)
    {
        node
            = (ArgumentListSyntax)base
                .VisitArgumentList(
                    node)!;

        if (node.Arguments.Count < 2)
        {
            return node;
        }

        return node
            .WithArguments(
                SortNamedAroundPositionals(
                    node
                        .Arguments,
                    argument =>
                        argument
                            .NameColon
                            ?.Name
                            .ToString()));
    }

    public override SyntaxNode? VisitAttributeArgumentList(
        AttributeArgumentListSyntax node)
    {
        node
            = (AttributeArgumentListSyntax)base
                .VisitAttributeArgumentList(
                    node)!;

        if (node.Arguments.Count < 2)
        {
            return node;
        }

        return node
            .WithArguments(
                SortNamedAroundPositionals(
                    node
                        .Arguments,
                    AttributeArgumentKey));
    }

    public override SyntaxNode? VisitInitializerExpression(
        InitializerExpressionSyntax node)
    {
        node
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
            return node;
        }

        if (node.Expressions.Count < 2)
        {
            return node;
        }

        if (!node
            .Expressions
            .All(expression => expression is AssignmentExpressionSyntax))
        {
            return node;
        }

        // An initializer whose entries straddle a conditional directive (e.g. a
        // `#if !NETSTANDARD2_0` block of map entries) must not be reordered, or an
        // entry is hoisted out of its guard and compiled unconditionally (CS0246).
        if (ConditionalDirectives.Spans(node))
        {
            return node;
        }

        return node
            .WithExpressions(
                SortNamedAroundPositionals(
                    node
                        .Expressions,
                    InitializerKey));
    }
}
