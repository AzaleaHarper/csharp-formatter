using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Drops an empty property pattern from a pattern that still says what it matches:
/// <c>Point(1, 2) { }</c> becomes <c>Point(1, 2)</c>, <c>x is Point { }</c> becomes
/// <c>x is Point</c> and <c>Point { } p</c> becomes <c>Point p</c> (spec § 12).
/// </summary>
/// <remarks>
/// A bare <c>{ }</c>, with or without a designation, is the not-null test and has nothing
/// else to say what it matches, so it stays. The positional and designation forms compile
/// wherever the original does; a type alone outside an <c>is</c> is a C# 9 type pattern
/// (CS8400 below), so there the braces stay below C# 9. A comment inside the braces has
/// no place once they are gone, so such a pattern is left as written.
/// </remarks>
public sealed class EmptyPropertyPatternRewriter
    : CSharpSyntaxRewriter
{
    private readonly bool _typePatternsAllowed;

    public EmptyPropertyPatternRewriter(
        bool typePatternsAllowed)
    {
        _typePatternsAllowed
            = typePatternsAllowed;
    }

    public override SyntaxNode? VisitRecursivePattern(
        RecursivePatternSyntax node)
    {
        // The rewritten node has no parent, so the position is read before the descent.
        var isTheWholeTestOfAnIs
            = node.Parent is IsPatternExpressionSyntax;

        node
            = (RecursivePatternSyntax)base
                .VisitRecursivePattern(
                    node)!;

        if (node.PropertyPatternClause is not
            {
                Subpatterns.Count: 0,
            } propertyClause
            || HoldsACommentOrDirective(
                propertyClause))
        {
            return node;
        }

        var trailingTrivia
            = node.GetTrailingTrivia();

        // Without a type, `(1)` reads back as a parenthesized constant pattern, not a
        // one-element positional pattern, so the braces are what keep its meaning.
        if (node.Type is null
            && node.PositionalPatternClause is
            {
                Subpatterns.Count: 1,
            })
        {
            return node;
        }

        if (node.PositionalPatternClause is not null)
        {
            var positional
                = node
                    .WithPropertyPatternClause(
                        null);

            return node.Designation is null
                ? positional
                    .WithTrailingTrivia(
                        trailingTrivia)
                : positional;
        }

        if (node.Type is not { } type)
        {
            return node;
        }

        if (node.Designation is { } designation)
        {
            return SyntaxFactory.DeclarationPattern(
                type,
                designation);
        }

        if (!_typePatternsAllowed && !isTheWholeTestOfAnIs)
        {
            return node;
        }

        return SyntaxFactory.TypePattern(
            type
                .WithTrailingTrivia(
                    trailingTrivia));
    }

    private static bool HoldsACommentOrDirective(
        PropertyPatternClauseSyntax propertyClause)
        => propertyClause
            .DescendantTrivia()
            .Any(
                static trivia => CommentTrivia.IsAny(
                    trivia)
                    || trivia.IsDirective);
}
