using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Normalises <c>// todo</c>, <c>//FIXME</c>, <c>// Hack:</c>, <c>// xxx</c> etc.
/// to canonical upper case, with exactly one space between the comment-syntax
/// prefix and the marker. Spec § 4.12 row "Canonical TODO marker".
/// </summary>
/// <remarks>
/// All four comment kinds are handled — <c>//</c>, <c>///</c>, <c>/* */</c>,
/// <c>/** */</c> — via <see cref="CommentLineEditor"/>, the same scaffolding
/// <see cref="TodoAuthorRewriter"/> uses. A trailing <c>\b</c> stops a marker
/// matching as a word prefix — <c>todos</c> / <c>hacky</c> are ordinary words.
/// </remarks>
public sealed class CanonicalTodoRewriter
    : CSharpSyntaxRewriter
{
    // Per physical comment line: an optional comment-syntax prefix (`//`, `///`,
    // ` * `, `/* `), then the marker.
    private static readonly Regex MarkerRegex
        = new(
            @"^(?<prefix>[/*\s]*)(?<marker>todo|fixme|hack|xxx)\b(?<rest>.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public CanonicalTodoRewriter()
        : base(
            visitIntoStructuredTrivia: false) { }

    /// <summary>
    /// Exactly one space between the comment-syntax prefix and the marker;
    /// a prefix-less line (a bare marker inside a block comment) is left as-is.
    /// </summary>
    private static string NormalisePrefix(
        string prefix)
        => string
            .IsNullOrWhiteSpace(
                prefix)
            ? prefix
            : prefix.TrimEnd() + " ";

    /// <summary>
    /// Returns the canonical form of <paramref name="line"/>, or null when it
    /// carries no marker or is already canonical.
    /// </summary>
    private static string? TryCanonicaliseLine(
        string line)
    {
        var match
            = MarkerRegex
                .Match(
                    line);

        if (!match
            .Success)
        {
            return null;
        }

        var canonical
            = NormalisePrefix(
                match.Groups["prefix"].Value)
                + match
                    .Groups["marker"]
                    .Value
                    .ToUpperInvariant()
                + match
                    .Groups["rest"]
                    .Value;

        return canonical == line
            ? null
            : canonical;
    }

    public override SyntaxTrivia VisitTrivia(
        SyntaxTrivia trivia)
        => CommentLineEditor
            .Edit(
                trivia,
                (_, line) => TryCanonicaliseLine(line));
}
