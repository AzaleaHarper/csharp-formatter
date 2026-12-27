using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Guard for the rewriters that reorder siblings: csf parses one preprocessor configuration
/// at a time, so moving an element across a conditional directive would put it in the wrong
/// branch under the configuration that turns the hidden branch on.
/// </summary>
internal static class ConditionalDirectives
{
    /// <summary>
    /// Whether a branch begins or ends between two items of the list, so that the items one
    /// configuration compiles are not those of another. Such a list is not split.
    /// </summary>
    public static bool Cut<T>(
        SeparatedSyntaxList<T> items)
        where T : SyntaxNode
        => items
            .GetSeparators()
            .Any(
                separator => Around(separator)
                    .Any(IsConditionalDirective))
        || items
            .Skip(1)
            .Any(
                item => item
                    .GetLeadingTrivia()
                    .Any(IsConditionalDirective))
        || items.Any(
            item => item
                .DescendantTrivia()
                .Count(
                    trivia => trivia.IsKind(SyntaxKind.IfDirectiveTrivia))
                != item
                    .DescendantTrivia()
                    .Count(
                        trivia => trivia.IsKind(
                            SyntaxKind.EndIfDirectiveTrivia)));

    private static IEnumerable<SyntaxTrivia> Around(
        SyntaxToken token)
        => token
            .LeadingTrivia
            .Concat(token.TrailingTrivia);

    public static bool IsConditionalDirective(
        SyntaxTrivia trivia)
        => trivia.Kind() is SyntaxKind.IfDirectiveTrivia
        or SyntaxKind.ElifDirectiveTrivia
        or SyntaxKind.ElseDirectiveTrivia
        or SyntaxKind.EndIfDirectiveTrivia;

    public static bool Spans(
        SyntaxNode node)
        => node
            .DescendantTrivia()
            .Any(IsConditionalDirective);
}
