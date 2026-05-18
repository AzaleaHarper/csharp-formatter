using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Inserts a <c>(@handle)</c> author tag after an untagged TODO-family marker —
/// <c>// TODO: x</c> becomes <c>// TODO(@handle): x</c>. The handle for each
/// comment's line comes from the <c>line → handle?</c> map supplied at
/// construction (built by <c>Csf.Io.GitBlameProvider</c> from <c>git blame</c>).
/// Spec § 4.12 row "Canonical TODO marker", author-tagging clause.
/// </summary>
/// <remarks>
/// Runs as the FIRST transform on the freshly parsed tree, so a comment's line
/// number still matches the file on disk that <c>git blame</c> indexed. Case is
/// left to <see cref="CanonicalTodoRewriter"/>, which runs later. A line with no
/// committed author (a <c>null</c> map entry — an uncommitted line) is left
/// untagged.
/// </remarks>
public sealed class TodoAuthorRewriter
    : CSharpSyntaxRewriter
{
    // Optional `tag` group detects an already-present `(...)` so a second run is
    // a no-op. The `\b` after the marker keeps "todos"/"hacky" from matching.
    private static readonly Regex MarkerRegex = new(
        @"^(?<slashes>//+\s*)(?<marker>todo|fixme|hack|xxx)\b(?<tag>\([^)]*\))?(?<rest>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WordMarkerRegex = new(
        @"\b(todo|fixme|hack|xxx)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IReadOnlyDictionary<int, string?> _lineToHandle;

    public TodoAuthorRewriter(
        IReadOnlyDictionary<int, string?> lineToHandle)
        : base(
            visitIntoStructuredTrivia: false)
        => _lineToHandle = lineToHandle;

    /// <summary>
    /// True when <paramref name="source"/> contains a TODO-family marker — a cheap
    /// gate so the caller only pays for <c>git blame</c> on relevant files.
    /// </summary>
    public static bool ContainsMarker(
        string source)
        => WordMarkerRegex
            .IsMatch(
                source);

    public override SyntaxTrivia VisitTrivia(
        SyntaxTrivia trivia)
    {
        if (!trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia))
        {
            return trivia;
        }

        var original
            = trivia
                .ToFullString();

        var match
            = MarkerRegex
                .Match(
                    original);

        if (!match.Success
            || match.Groups["tag"].Success)
        {
            return trivia;
        }

        var line = trivia.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

        if (!_lineToHandle.TryGetValue(line, out var handle)
            || handle is null)
        {
            return trivia;
        }

        var tagged
            = $"{match
                .Groups["slashes"]
                .Value}"
                + $"{match
                    .Groups["marker"]
                    .Value}(@{handle})"
                + $"{match
                    .Groups["rest"]
                    .Value}";

        return SyntaxFactory.Comment(
            tagged);
    }
}
