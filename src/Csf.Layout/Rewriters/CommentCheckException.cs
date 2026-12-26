using Microsoft.CodeAnalysis;

namespace Csf.Layout.Rewriters;

/// <summary>
/// A rewriter would drop or copy a comment, so the file is not rewritten. The message is the
/// check's own account; the properties let a caller say it in terms of the file: which
/// comment, of the tree the rewriter was given, and what would happen to it.
/// </summary>
public sealed class CommentCheckException
    : InvalidOperationException
{
    internal CommentCheckException(
        string culprit,
        int droppedCount,
        string message,
        int repeatedCount,
        SyntaxTrivia trivia)
        : base(message)
    {
        Culprit
            = culprit;

        DroppedCount
            = droppedCount;

        RepeatedCount
            = repeatedCount;

        Trivia
            = trivia;
    }

    /// <summary>The rewriter, by its name.</summary>
    public string Culprit { get; }

    /// <summary>How many different comments it would drop.</summary>
    public int DroppedCount { get; }

    /// <summary>How many different comments it would copy.</summary>
    public int RepeatedCount { get; }

    /// <summary>
    /// The first comment it would drop, or copy when it drops none, in the tree it was given;
    /// the default value when the check could not single one out.
    /// </summary>
    public SyntaxTrivia Trivia { get; }
}
