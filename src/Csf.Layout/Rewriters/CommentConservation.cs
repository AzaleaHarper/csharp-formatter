using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Checks that the rewriters neither drop nor duplicate a comment.
/// </summary>
/// <remarks>
/// The round-trip check compares the rendered output with the rewritten tree, so a rewriter
/// that loses or copies a comment passes it. Comments are compared as a multiset because the
/// reorder and alphabetize rewriters move whole members, and case- and
/// whitespace-insensitively because <see cref="CanonicalTodoRewriter"/> changes marker case.
/// </remarks>
internal static class CommentConservation
{
    /// <summary>
    /// True when <paramref name="rewritten"/> holds the comments of <paramref name="node"/>,
    /// each as often as it does.
    /// </summary>
    public static bool Holds(
        SyntaxNode node,
        SyntaxNode? rewritten)
        => ReferenceEquals(
            node,
            rewritten)
        || (rewritten is null
            ? Comments(node).Count
                == 0
            : Same(
                Comments(node),
                Comments(rewritten)));

    /// <summary>
    /// What <paramref name="rewriter"/> makes of <paramref name="node"/> with every comment
    /// kept: where a plain run loses one, a careful run that leaves that place alone, and
    /// <paramref name="node"/> itself when even that does not keep them all.
    /// </summary>
    public static SyntaxNode Rewrite(
        CSharpSyntaxRewriter rewriter,
        SyntaxNode node)
    {
        var rewritten
            = rewriter.Visit(node);

        if (Holds(
            node,
            rewritten))
        {
            return rewritten;
        }

        var careful
            = rewriter is CommentKeepingRewriter keeping
            ? keeping
                .LeavingWhatWouldLoseAComment()
                .Visit(node)
            : node;

        return Holds(
            node,
            careful)
            ? careful
            : node;
    }

    /// <summary>
    /// Throws when <paramref name="output"/> holds a different multiset of comments than
    /// <paramref name="input"/>, naming the first rewriter that changed it; the caller reports
    /// the message and leaves the file unchanged.
    /// </summary>
    public static void Verify(
        CompilationUnitSyntax input,
        CompilationUnitSyntax output,
        IReadOnlyList<CSharpSyntaxRewriter> rewriters)
    {
        if (ReferenceEquals(
            input,
            output))
        {
            return;
        }

        var before
            = Comments(input);

        if (Same(
            before,
            Comments(output)))
        {
            return;
        }

        // Re-running the rewriters one at a time is paid only on failure.
        SyntaxNode node
            = input;

        var current
            = before;

        foreach (var rewriter in rewriters)
        {
            var next
                = rewriter.Visit(node);

            if (!ReferenceEquals(
                next,
                node))
            {
                var nextComments
                    = Comments(next);

                if (!Same(
                    current,
                    nextComments))
                {
                    throw Failure(
                        next,
                        nextComments,
                        current,
                        node,
                        rewriter
                            .GetType()
                            .Name);
                }

                current
                    = nextComments;
            }

            node
                = next;
        }

        throw Failure(
            output,
            Comments(output),
            before,
            input,
            "the syntactic rewriters");
    }

    /// <summary>
    /// As <see cref="Verify(CompilationUnitSyntax, CompilationUnitSyntax, IReadOnlyList{CSharpSyntaxRewriter})"/>
    /// for the semantic rewriters, which cannot be re-run because each binds to the model
    /// of the tree it visited: the culprit is named from the recorded steps instead. A step
    /// that deletes code may lose the comments on it but never copy one.
    /// </summary>
    public static void Verify(
        CompilationUnitSyntax input,
        IReadOnlyList<RewriteStep> steps)
    {
        if (steps.Count == 0)
        {
            return;
        }

        var before
            = Comments(input);

        if (Same(
            before,
            Comments(steps[^1].Output)))
        {
            return;
        }

        var current
            = before;

        SyntaxNode given
            = input;

        foreach (var step in steps)
        {
            var next
                = Comments(step.Output);

            var kept
                = step.MayDropComments
                ? NoneAdded(
                    next,
                    current)
                : Same(
                    current,
                    next);

            if (!kept)
            {
                throw Failure(
                    step.Output,
                    next,
                    current,
                    given,
                    step.Name);
            }

            current
                = next;

            given
                = step.Output;
        }
    }

    // Directives and the code they switch off count as comments do: a rewrite that builds new
    // nodes over `"a" + #if X "x" + #endif b` would delete that branch's code, unseen by the
    // round-trip check, which compares the output with the rewritten tree.
    private static Dictionary<string, (int Count, string Text)> Comments(
        SyntaxNode root)
    {
        Dictionary<string, (int Count, string Text)> comments
            = new(StringComparer.Ordinal);

        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            if (!CommentTrivia.IsAnyOrDirective(trivia))
            {
                continue;
            }

            var text
                = trivia.ToFullString();

            var key
                = Key(text);

            comments[key]
                = comments.TryGetValue(
                    key,
                    out var seen)
                ? (seen.Count + 1,
                   seen.Text)
                : (1,
                   text.Trim());
        }

        return comments;
    }

    private static bool Same(
        Dictionary<string, (int Count, string Text)> left,
        Dictionary<string, (int Count, string Text)> right)
        => left.Count == right.Count
        && left.All(
            pair => right.TryGetValue(
                pair.Key,
                out var other)
                && other.Count
                    == pair
                        .Value
                        .Count);

    private static bool NoneAdded(
        Dictionary<string, (int Count, string Text)> after,
        Dictionary<string, (int Count, string Text)> before)
        => after.All(
            pair => before.TryGetValue(
                pair.Key,
                out var other)
                && pair
                    .Value
                    .Count
                    <= other.Count);

    // What `culprit` did to the comments of `given`, the tree it was handed: the check's
    // account in words, and the first comment it would drop (or copy, when it drops none).
    private static CommentCheckException Failure(
        SyntaxNode written,
        Dictionary<string, (int Count, string Text)> after,
        Dictionary<string, (int Count, string Text)> before,
        SyntaxNode given,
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
            = new(2);

        if (lost.Count > 0)
        {
            parts.Add($"drop {lost.Count} ({Sample(lost)})");
        }

        if (added.Count > 0)
        {
            parts.Add($"duplicate {added.Count} ({Sample(added)})");
        }

        var message
            = $"comment check failed: {culprit} would {string.Join(
                " and ",
                parts)}; file left unchanged";

        // A dropped comment is named before a copied one; of several, the first in the tree.
        HashSet<string> named
            = new(
                (lost.Count > 0
                    ? lost
                    : added)
                    .Select(Key),
                StringComparer.Ordinal);

        return new CommentCheckException(
            culprit,
            lost.Count,
            message,
            added.Count,
            FirstNamed(
                given,
                named,
                written));
    }

    private static List<string> Differences(
        Dictionary<string, (int Count, string Text)> from,
        Dictionary<string, (int Count, string Text)> to)
        => from
            .Where(
                pair => pair
                    .Value
                    .Count
                    > (to.TryGetValue(
                        pair.Key,
                        out var other)
                        ? other.Count
                        : 0))
            .Select(
                static pair => pair
                    .Value
                    .Text)
            .ToList();

    private static string Sample(
        List<string> texts)
    {
        var first
            = texts[0]
                .Split('\n')[0]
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

    // The comment of `given` a message should name: the first with a `named` text that
    // `written` does not hold in its turn. A rewriter that keeps the comments' order drops
    // exactly that one; for any other, the first comment with such a text stands for it.
    private static SyntaxTrivia FirstNamed(
        SyntaxNode given,
        HashSet<string> named,
        SyntaxNode written)
    {
        var writtenKeys
            = CommentsInOrder(written)
                .Select(
                    trivia => Key(trivia.ToFullString()))
                .ToList();

        var turn
            = 0;

        foreach (var trivia in CommentsInOrder(given))
        {
            var key
                = Key(trivia.ToFullString());

            if (turn < writtenKeys.Count
                && writtenKeys[turn] == key)
            {
                turn++;

                continue;
            }

            if (named.Contains(key))
            {
                return trivia;
            }
        }

        return CommentsInOrder(given)
            .FirstOrDefault(
                trivia => named.Contains(
                    Key(trivia.ToFullString())));
    }

    private static IEnumerable<SyntaxTrivia> CommentsInOrder(
        SyntaxNode root)
        => root
            .DescendantTrivia(descendIntoTrivia: true)
            .Where(CommentTrivia.IsAnyOrDirective);

    private static string Key(
        string text)
    {
        StringBuilder key
            = new(text.Length);

        foreach (var character in text)
        {
            if (!char.IsWhiteSpace(character))
            {
                key.Append(
                    char.ToLowerInvariant(character));
            }
        }

        return key.ToString();
    }

    /// <summary>
    /// The tree after one rewriter changed it, for <see cref="Verify(CompilationUnitSyntax, IReadOnlyList{RewriteStep})"/>.
    /// </summary>
    internal readonly record struct RewriteStep(
        string Name,
        SyntaxNode Output,
        bool MayDropComments);
}
