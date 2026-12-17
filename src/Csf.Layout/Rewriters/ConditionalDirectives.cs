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
    public static bool IsConditionalDirective(
        SyntaxTrivia trivia)
        => trivia
            .Kind() is SyntaxKind.IfDirectiveTrivia
                or SyntaxKind.ElifDirectiveTrivia
                or SyntaxKind.ElseDirectiveTrivia
                or SyntaxKind.EndIfDirectiveTrivia;

    public static bool Spans(
        SyntaxNode node)
        => node
            .DescendantTrivia()
            .Any(
                IsConditionalDirective);
}
