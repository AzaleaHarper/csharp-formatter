using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Normalises <c>// todo</c>, <c>//FIXME</c>, <c>// Hack:</c>, <c>// xxx</c> etc.
/// to canonical case. Spec § 4.12 row "Canonical TODO marker". Author tagging
/// (<c>TODO(@user)</c>) is deferred — needs git blame data not available here.
/// </summary>
public sealed class CanonicalTodoRewriter
    : CSharpSyntaxRewriter
{
    // The trailing \b stops a marker matching as a word prefix — "todos" and
    // "hacky" are ordinary comments, not markers, and must be left untouched.
    private static readonly Regex MarkerRegex = new(
        @"^(?<slashes>//+\s*)(?<marker>todo|fixme|hack|xxx)\b(?<rest>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public CanonicalTodoRewriter()
        : base(
            visitIntoStructuredTrivia: false) { }

    // "//todo" => "// TODO"; ensure exactly one space between slashes and marker.
    private static string NormaliseLeadingSlashes(
        string raw)
    {
        var slashes
            = raw
                .TrimEnd();

        return $"{slashes} ";
    }

    public override SyntaxTrivia VisitTrivia(
        SyntaxTrivia trivia)
    {
        if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
        {
            return base
                .VisitTrivia(
                    trivia);
        }

        var original
            = trivia
                .ToFullString();

        var match
            = MarkerRegex
                .Match(
                    original);

        if (!match
            .Success)
        {
            return trivia;
        }

        var canonical
            = $"{NormaliseLeadingSlashes(
                match
                    .Groups["slashes"]
                    .Value)}"
                + $"{match
                    .Groups["marker"]
                    .Value
                    .ToUpperInvariant()}"
                + $"{match
                    .Groups["rest"]
                    .Value}";

        return canonical == original
            ? trivia
            : SyntaxFactory.Comment(
                canonical);
    }
}
