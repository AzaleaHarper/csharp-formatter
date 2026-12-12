using System.Text;
using Csf.Layout.Visitors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Checks that the syntactic rewriters neither drop nor duplicate a comment. The round-trip
/// check compares the rendered output with the REWRITTEN tree, so a rewriter that loses or
/// copies a comment passes it (2026-12-12: the attribute and declaration splitters did both).
/// This compares the comments of the pipeline's input and output as a multiset: their order
/// may change (the reorder and alphabetize rewriters move whole members with their comments),
/// the count of each may not. Comments compare case- and whitespace-insensitively, since
/// <see cref="CanonicalTodoRewriter"/> canonicalises TODO markers by design.
/// </summary>
internal static class CommentConservation
{
    /// <summary>
    /// Throws when <paramref name="output"/> holds a different multiset of comments than
    /// <paramref name="input"/>, naming the first rewriter that changed it. FormatRunner
    /// reports the message as the file's error and leaves the file unchanged.
    /// </summary>
    public static void Verify(
        CompilationUnitSyntax input,
        CompilationUnitSyntax output,
        IReadOnlyList<CSharpSyntaxRewriter> rewriters)
    {
        if (ReferenceEquals(input, output))
        {
            return;
        }

        var before
            = Comments(
                input);

        if (Same(before, Comments(output)))
        {
            return;
        }

        // Only on failure: re-run the rewriters one at a time to name the culprit.
        SyntaxNode node
            = input;

        var current
            = before;

        foreach (var rewriter in rewriters)
        {
            var next
                = rewriter
                    .Visit(
                        node);

            if (!ReferenceEquals(
                next,
                node))
            {
                var nextComments
                    = Comments(
                        next);

                if (!Same(
                    current,
                    nextComments))
                {
                    throw new InvalidOperationException(
                        Message(
                            nextComments,
                            current,
                            rewriter
                                .GetType()
                                .Name));
                }

                current
                    = nextComments;
            }

            node
                = next;
        }

        throw new InvalidOperationException(
            Message(
                Comments(
                    output),
                before,
                "the syntactic rewriters"));
    }

    private static Dictionary<string, (int Count, string Text)> Comments(
        SyntaxNode root)
    {
        Dictionary<string, (int Count, string Text)> comments
            = new(
                StringComparer.Ordinal);

        foreach (var trivia in root
                .DescendantTrivia(
                    descendIntoTrivia: true))
        {
            if (!CommentVisitor
                .IsComment(
                    trivia))
            {
                continue;
            }

            var text
                = trivia
                    .ToFullString();

            var key
                = Key(
                    text);

            comments[key]
                = comments
                    .TryGetValue(
                        key,
                        out var seen)
                    ? (
                        seen.Count + 1,
                        seen
                            .Text)
                    : (
                        1,
                        text
                            .Trim());
        }

        return comments;
    }

    private static string Key(
        string text)
    {
        StringBuilder key
            = new(
                text.Length);

        foreach (var character in text)
        {
            if (!char
                .IsWhiteSpace(
                    character))
            {
                key
                    .Append(
                        char
                            .ToLowerInvariant(
                                character));
            }
        }

        return key
            .ToString();
    }

    private static bool Same(
        Dictionary<string, (int Count, string Text)> left,
        Dictionary<string, (int Count, string Text)> right)
        => left.Count == right.Count
            && left
                .All(
                    pair =>
                        right
                            .TryGetValue(
                                pair.Key,
                                out var other)
                        && other.Count == pair.Value.Count);

    private static string Message(
        Dictionary<string, (int Count, string Text)> after,
        Dictionary<string, (int Count, string Text)> before,
        string culprit)
    {
        var lost
            = Differences(
                before,
                after);

        var added
            = Differences(
                after,
                before);

        List<string> parts
            = new(
                2);

        if (lost.Count > 0)
        {
            parts
                .Add(
                    $"drop {lost
                        .Count} ({Sample(
                        lost)})");
        }

        if (added.Count > 0)
        {
            parts
                .Add(
                    $"duplicate {added
                        .Count} ({Sample(
                        added)})");
        }

        return $"comment check failed: {culprit} would {string
            .Join(
                " and ",
                parts)}; file left unchanged";
    }

    private static List<string> Differences(
        Dictionary<string, (int Count, string Text)> from,
        Dictionary<string, (int Count, string Text)> to)
        => from
            .Where(
                pair =>
                    pair.Value.Count > (to.TryGetValue(pair.Key, out var other) ? other.Count : 0))
            .Select(
                static pair =>
                    pair
                        .Value
                        .Text)
            .ToList();

    private static string Sample(
        List<string> texts)
    {
        var first
            = texts[0]
                .Split(
                    '\n')[0]
                .Trim();

        if (first.Length > 60)
        {
            first
                = first[..60] + "…";
        }

        return texts.Count == 1
            ? $"'{first}'"
            : $"'{first}' and {texts.Count - 1} more";
    }
}
