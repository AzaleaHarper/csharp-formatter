using Csf.Layout.Rewriters;
using Microsoft.CodeAnalysis;

namespace Csf.Cli;

/// <summary>
/// What csf says when it refuses a file over a comment: which comment, on which line of the
/// file as it was read, and what would have happened to it. The checks that refuse know the
/// comment in the tree they worked on; <see cref="CommentPlace"/> finds it in the file.
/// </summary>
internal static class Refusal
{
    // The lines listed for a comment that is one of several with the same text.
    private const int MaxListedLines
        = 5;

    /// <summary>
    /// The sentence for a failed round-trip check and the line it is about; the check's own
    /// reason, with no line, when the failure is not about a comment.
    /// </summary>
    public static (int? Line, string Sentence) For(
        RoundTripFailure failure,
        string fileText)
    {
        if (failure.Fault == CommentFault.None
            || failure
                .Trivia
                .RawKind
                == 0)
        {
            return (null,
                    $"round-trip check failed: {failure.Reason}");
        }

        return Said(
            failure.Fault,
            fileText,
            "",
            failure.Trivia);
    }

    /// <summary>
    /// The sentence for a rewriter's failed comment check and the line it is about; the
    /// check's own account, with no line, when it could not single a comment out.
    /// </summary>
    public static (int? Line, string Sentence) For(
        CommentCheckException exception,
        string fileText)
    {
        if (exception
            .Trivia
            .RawKind
            == 0)
        {
            return (null,
                    WithoutItsEnding(exception.Message));
        }

        var isDropped
            = exception.DroppedCount > 0;

        var others
            = (isDropped
                ? exception.DroppedCount
                : exception.RepeatedCount)
            - 1;

        var deed
            = isDropped
            ? "would drop it"
            : "would copy it";

        var who
            = others > 0
            ? $" ({exception.Culprit} {deed} and {others} more)"
            : $" ({exception.Culprit} {deed})";

        return Said(
            isDropped
                ? CommentFault.Lost
                : CommentFault.Repeated,
            fileText,
            who,
            exception.Trivia);
    }

    // The check's account ends with what happens to the file, which the caller says itself.
    private static string WithoutItsEnding(
        string message)
    {
        const string Ending
            = "; file left unchanged";

        return message.EndsWith(
            Ending,
            StringComparison.Ordinal)
            ? message[..^Ending.Length]
            : message;
    }

    private static (int? Line, string Sentence) Said(
        CommentFault fault,
        string fileText,
        string who,
        SyntaxTrivia trivia)
    {
        var found
            = CommentPlace.Find(
                fileText,
                trivia);

        var noun
            = CommentPlace.NounFor(trivia);

        var text
            = found?.Text
            ?? CommentPlace.Shown(trivia);

        var whichOne
            = found is
            {
                OneOfLines.Count: > 1,
            }
            ? $"one of the {found.OneOfLines.Count} {Plural(noun)}"
            : $"the {noun}";

        var where
            = found is
            {
                OneOfLines.Count: > 1,
            }
            ? $" (on lines {Listed(found.OneOfLines)})"
            : "";

        var sentence
            = fault switch
            {
                CommentFault.Changed => $"csf would change {whichOne} \"{text}\"{where}{who}",
                CommentFault.Moved => $"csf would move {whichOne} \"{text}\"{where}{who}",
                CommentFault.Repeated => $"csf would write {whichOne} \"{text}\" twice{where}{who}",
                _ => $"csf cannot place {whichOne} \"{text}\"{where}{who}",
            };

        return (found?.Line,
                sentence);
    }

    private static string Plural(
        string noun)
        => noun switch
        {
            "comment" => "comments",
            "directive" => "directives",
            _ => $"pieces of {noun}",
        };

    // "14, 30 and 52"; past MaxListedLines the rest is counted.
    private static string Listed(
        IReadOnlyList<int> lines)
    {
        if (lines.Count > MaxListedLines)
        {
            return $"{string.Join(
                ", ",
                lines.Take(
                    MaxListedLines))} and {lines.Count - MaxListedLines} more";
        }

        return $"{string.Join(
            ", ",
            lines.Take(
                lines.Count - 1))} and {lines[^1]}";
    }
}
