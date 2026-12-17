using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Writes a <c>todo</c>, <c>fixme</c>, <c>hack</c> or <c>xxx</c> comment marker in upper
/// case with one space between the comment prefix and the marker (spec § 12).
/// </summary>
/// <remarks>
/// The <c>\b</c> after the marker keeps <c>todos</c> and <c>hacky</c> ordinary words.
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

    public override SyntaxTrivia VisitTrivia(
        SyntaxTrivia trivia)
        => CommentLineEditor
            .Edit(
                trivia,
                TryCanonicaliseLine);

    // Null means the line carries no marker or is already canonical.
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
                match
                    .Groups["prefix"]
                    .Value)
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

    // A bare marker inside a block comment has no prefix to normalise.
    private static string NormalisePrefix(
        string prefix)
        => string
            .IsNullOrWhiteSpace(
                prefix)
            ? prefix
            : prefix.TrimEnd() + " ";
}
