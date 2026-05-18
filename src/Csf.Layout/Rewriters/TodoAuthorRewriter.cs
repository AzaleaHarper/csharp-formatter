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
/// resolved author (a <c>null</c> map entry) is left untagged.
/// <para>
/// A marker is only tagged when it is immediately followed by <c>:</c> or by a
/// parenthetical <c>(…)</c> — so a comment that merely starts with the word
/// (<c>// TODO author tagging</c>) is not mistaken for a task. All four comment
/// kinds are handled (<c>//</c>, <c>///</c>, <c>/* */</c>, <c>/** */</c>); the
/// marker is located per physical line so a multi-line block comment tags the
/// right line.
/// </para>
/// </remarks>
public sealed class TodoAuthorRewriter
    : CSharpSyntaxRewriter
{
    private static readonly SyntaxKind[] CommentKinds =
    [
        SyntaxKind.MultiLineCommentTrivia,
        SyntaxKind.MultiLineDocumentationCommentTrivia,
        SyntaxKind.SingleLineCommentTrivia,
        SyntaxKind.SingleLineDocumentationCommentTrivia,
    ];

    // Per physical comment line: an optional comment-syntax prefix (`//`, `///`,
    // ` * `, `/* `), the marker, an optional already-present `(…)`, then the
    // rest. The marker counts as a real task only when an `(…)` follows it or
    // the rest begins with `:` — see TryTagLine.
    private static readonly Regex MarkerLineRegex = new(
        @"^(?<prefix>[/*\s]*)(?<marker>todo|fixme|hack|xxx)(?<existing>\([^)]*\))?(?<rest>.*)$",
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

    /// <summary>
    /// Returns the tagged form of <paramref name="line"/>, or null when the line
    /// carries no untagged real marker or no handle is known for
    /// <paramref name="fileLine"/>.
    /// </summary>
    private string? TryTagLine(
        int fileLine,
        string line)
    {
        var match
            = MarkerLineRegex
                .Match(
                    line);

        if (!match
            .Success)
        {
            return null;
        }

        // A marker already carrying a parenthetical — an author tag or any
        // other annotation such as `(Task 20)` — is left untouched (spec D6).
        if (match.Groups["existing"].Success)
        {
            return null;
        }

        var rest
            = match
                .Groups["rest"]
                .Value;

        // A real task is a marker immediately followed by `:`; a marker that is
        // just a word in prose (`// TODO author tagging`) is not tagged.
        if (!rest
            .StartsWith(
                ':'))
        {
            return null;
        }

        if (!_lineToHandle.TryGetValue(fileLine, out var handle)
            || handle is null)
        {
            return null;
        }

        return $"{match
            .Groups["prefix"]
            .Value}"
            + $"{match
                .Groups["marker"]
                .Value}(@{handle})"
            + rest;
    }

    public override SyntaxTrivia VisitTrivia(
        SyntaxTrivia trivia)
    {
        if (!CommentKinds
            .Contains(
                trivia
                .Kind()))
        {
            return trivia;
        }

        var triviaStartLine
            = trivia
                .GetLocation()
                .GetLineSpan()
                .StartLinePosition
                .Line;

        var lines
            = trivia
                .ToFullString()
                .Split(
                    '\n');

        var changed = false;

        for (
            var index = 0;
            index < lines.Length;
            index++)
        {
            // 1-based file line; git blame is 1-based.
            var tagged = TryTagLine(
                triviaStartLine + index + 1,
                lines[index]);

            if (tagged is null)
            {
                continue;
            }

            lines[index] = tagged;

            changed = true;
        }

        if (!changed)
        {
            return trivia;
        }

        // Re-parse so the reconstructed trivia keeps its original kind (a `///`
        // doc comment stays a doc comment).
        return SyntaxFactory
            .ParseLeadingTrivia(
                string.Join(
                '\n',
                lines))
            .First();
    }
}
