using Microsoft.CodeAnalysis;

namespace Csf.Cli;

/// <summary>What the round-trip check found wrong with a comment or a directive.</summary>
public enum CommentFault
{
    /// <summary>The failure is not about one: tokens differ, or the output does not parse.</summary>
    None,
    /// <summary>The output does not hold it.</summary>
    Lost,
    /// <summary>The output holds it more often than the original does.</summary>
    Repeated,
    /// <summary>The output holds another text where it stood.</summary>
    Changed,
    /// <summary>The output holds it in another place.</summary>
    Moved,
}

/// <summary>
/// Why the output of a format pass is not safe to write: <paramref name="Reason"/> in the
/// check's own words and, when a comment or a directive is what failed,
/// <paramref name="Fault"/> and the <paramref name="Trivia"/> it happened to, which is one of
/// the tree the output was compared with.
/// </summary>
public sealed record RoundTripFailure(
    string Reason,
    CommentFault Fault = CommentFault.None,
    SyntaxTrivia Trivia = default);
