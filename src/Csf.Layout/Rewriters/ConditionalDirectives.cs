using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Shared guard for rewriters that reorder sibling syntax (switch arms/sections,
/// object-initializer assignments, call arguments). csf parses a single
/// preprocessor configuration, so reordering elements that straddle a conditional
/// <c>#if</c>/<c>#elif</c>/<c>#else</c>/<c>#endif</c> directive moves them across
/// the branch boundary — corrupting the directive and breaking the build under the
/// configuration that activates the hidden branch (e.g. a <c>#if !NETSTANDARD2_0</c>
/// initializer entry hoisted out of its guard, CS0246).
/// </summary>
internal static class ConditionalDirectives
{
    /// <summary>
    /// One of the four directives that bound a conditional branch:
    /// <c>#if</c>, <c>#elif</c>, <c>#else</c> or <c>#endif</c>.
    /// </summary>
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
