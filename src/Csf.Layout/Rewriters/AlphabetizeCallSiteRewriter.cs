using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Alphabetises name-bound argument lists where reordering is always safe
/// (spec § 4.12): a fully-named call argument list, object / <c>with</c>
/// initializer assignments, and the named tail of an attribute argument list.
/// Mixed positional+named call lists are left alone — positional order is
/// semantic.
/// </summary>
public sealed class AlphabetizeCallSiteRewriter : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitArgumentList(ArgumentListSyntax node)
    {
        node = (ArgumentListSyntax)base.VisitArgumentList(node)!;
        if (node.Arguments.Count < 2) return node;
        if (!node.Arguments.All(argument => argument.NameColon is not null)) return node;

        return node.WithArguments(SortElements(
            node.Arguments, argument => argument.NameColon!.Name.ToString(), positionalHead: 0));
    }

    public override SyntaxNode? VisitAttributeArgumentList(AttributeArgumentListSyntax node)
    {
        node = (AttributeArgumentListSyntax)base.VisitAttributeArgumentList(node)!;
        int positionalHead = node.Arguments.TakeWhile(IsPositionalAttributeArgument).Count();
        if (node.Arguments.Count - positionalHead < 2) return node;

        return node.WithArguments(SortElements(node.Arguments, AttributeArgumentKey, positionalHead));
    }

    public override SyntaxNode? VisitInitializerExpression(InitializerExpressionSyntax node)
    {
        node = (InitializerExpressionSyntax)base.VisitInitializerExpression(node)!;
        if (!node.IsKind(SyntaxKind.ObjectInitializerExpression)
            && !node.IsKind(SyntaxKind.WithInitializerExpression))
        {
            return node;
        }
        if (node.Expressions.Count < 2) return node;
        if (!node.Expressions.All(expression => expression is AssignmentExpressionSyntax)) return node;

        return node.WithExpressions(SortElements(node.Expressions, InitializerKey, positionalHead: 0));
    }

    private static string AttributeArgumentKey(AttributeArgumentSyntax argument)
        => argument.NameEquals?.Name.ToString()
           ?? argument.NameColon?.Name.ToString()
           ?? string.Empty;

    private static string InitializerKey(ExpressionSyntax expression)
        => ((AssignmentExpressionSyntax)expression).Left.ToString();

    private static bool IsPositionalAttributeArgument(AttributeArgumentSyntax argument)
        => argument.NameEquals is null && argument.NameColon is null;

    private static SeparatedSyntaxList<T> SortElements<T>(
        SeparatedSyntaxList<T> elements, Func<T, string> keyOf, int positionalHead)
        where T : SyntaxNode
    {
        T[] nodes = [.. elements];
        T[] reordered =
        [
            .. nodes.Take(positionalHead),
            .. nodes.Skip(positionalHead).OrderBy(keyOf, StringComparer.Ordinal),
        ];

        // Keep every separator (and its trivia) at its original slot; swap only
        // the element nodes. Even slots are nodes, odd slots are separators.
        SyntaxNodeOrTokenList withSeparators = elements.GetWithSeparators();
        var rebuilt = new List<SyntaxNodeOrToken>(withSeparators.Count);
        for (int slot = 0; slot < withSeparators.Count; slot++)
        {
            rebuilt.Add(slot % 2 == 0 ? reordered[slot / 2] : withSeparators[slot]);
        }
        return SyntaxFactory.SeparatedList<T>(rebuilt);
    }
}
