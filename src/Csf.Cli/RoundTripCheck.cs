using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Cli;

/// <summary>
/// The post-render safety check: the formatter's output, reparsed, must carry the input's
/// token sequence and every one of its comments and preprocessor directives, or the file
/// keeps its original text.
/// </summary>
/// <remarks>
/// C# parses are unambiguous, so an identical token stream means identical semantics; a
/// reorder that rewrote a declaration but missed a call site fails here. A comment or
/// directive is compared with its whitespace collapsed, since the renderer may re-indent it
/// and strips trailing whitespace (spec § 1). The text of a doc comment is made of tokens,
/// compared without the spaces that end its lines and otherwise as written. Disabled text
/// (an inactive <c>#if</c> branch) must match byte for byte: csf never reformats it (spec
/// § 14), and it may hold a string literal whose value would change in the build where the
/// branch is active.
/// </remarks>
public static partial class RoundTripCheck
{
    /// <summary>
    /// Test-only seam: when set on the calling async flow, the tree-based <c>IsSafe</c>
    /// fails with this reason instead of checking, so a test can drive the round-trip
    /// failure paths without a layout bug to lean on. Async-local so a test's forced failure
    /// never reaches a test running in parallel.
    /// </summary>
    internal static readonly AsyncLocal<string?> ForcedFailureReasonForTesting
        = new();

    /// <summary>
    /// Test-only seam: when set on the calling async flow, the check reads the output without
    /// the first comment that has this text, as if the layout had dropped it, so a test can
    /// drive a refusal over a comment without a gap in the layout to lean on.
    /// </summary>
    internal static readonly AsyncLocal<string?> LostCommentForTesting
        = new();

    /// <summary>
    /// The text a comment or directive is compared by.
    /// </summary>
    internal static string BodyOf(
        SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.DisabledTextTrivia)
        ? trivia.ToFullString()
        : CollapseWhitespace(trivia.ToFullString());

    // So a re-indented continuation line or a stripped trailing space (spec § 1) passes.
    private static string CollapseWhitespace(
        string text)
        => AllWhitespace()
            .Replace(
                text,
                " ")
            .Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex AllWhitespace();

    /// <summary>
    /// What makes <paramref name="formattedSource"/> unsafe to write in place of
    /// <paramref name="originalTree"/>; null when it parses without errors with that tree's
    /// token stream and every comment and directive of it.
    /// </summary>
    public static RoundTripFailure? Failure(
        string formattedSource,
        SyntaxTree originalTree,
        CSharpParseOptions? parseOptions = null)
    {
        if (ForcedFailureReasonForTesting.Value is { } forcedFailureReason)
        {
            return new RoundTripFailure(forcedFailureReason);
        }

        // The output is parsed in the configuration the original was: a pass formatting an
        // #if branch (spec § 14) defines symbols, and the rewritten tree it is compared
        // with no longer carries its parse options.
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                LostCommentForTesting.Value is { } lostComment
                    ? WithoutFirst(
                        formattedSource,
                        lostComment)
                    : formattedSource,
                parseOptions);

        return ParseFailure(syntaxTree)
            ?? TokenFailure(
                syntaxTree,
                originalTree)
            ?? CommentFailure(
                syntaxTree,
                originalTree);
    }

    private static string WithoutFirst(
        string source,
        string text)
    {
        var at
            = source.IndexOf(
                text,
                StringComparison.Ordinal);

        return at < 0
            ? source
            : source.Remove(
                at,
                text.Length);
    }

    private static RoundTripFailure? ParseFailure(
        SyntaxTree formattedTree)
    {
        var diagnostics
            = MalformedTreeDiagnostics.In(formattedTree);

        return diagnostics.Count == 0
            ? null
            : new RoundTripFailure(
                $"output has {diagnostics.Count} parse errors; first: {diagnostics[0]}");
    }

    // End-of-file tokens are left out: a reparse adds one to any non-empty input.
    private static RoundTripFailure? TokenFailure(
        SyntaxTree formattedTree,
        SyntaxTree originalTree)
    {
        var originalTokens
            = SignificantTokens(originalTree);

        var formattedTokens
            = SignificantTokens(formattedTree);

        if (originalTokens.Count != formattedTokens.Count)
        {
            return new RoundTripFailure(
                $"token count changed: {originalTokens.Count} → {formattedTokens.Count}");
        }

        for (int index = 0;
             index < originalTokens.Count;
             index++)
        {
            var originalToken
                = originalTokens[index];

            var formattedToken
                = formattedTokens[index];

            if (formattedToken.Kind != originalToken.Kind
                || originalToken.Text != formattedToken.Text)
            {
                return new RoundTripFailure(
                    $"token #{index} changed: {originalToken.Kind}/'{originalToken.Text}' → {formattedToken.Kind}/'{formattedToken.Text}'");
            }
        }

        return null;
    }

    private static List<(SyntaxKind Kind, string Text)> SignificantTokens(
        SyntaxTree syntaxTree)
    {
        List<(SyntaxKind Kind, string Text)> tokens
            = [];

        foreach (var token in syntaxTree
            .GetRoot()
            .DescendantTokens(descendIntoTrivia: true))
        {
            var kind
                = token.Kind();

            if (kind == SyntaxKind.EndOfFileToken)
            {
                continue;
            }

            if (kind == SyntaxKind.XmlTextLiteralNewLineToken)
            {
                DropTheSpacesThatEndADocCommentLine(tokens);
            }

            tokens.Add(
                (kind,
                 token.Text));
        }

        return tokens;
    }

    // A doc comment's text is made of tokens, one or more to a line, and the renderer strips
    // the spaces at the end of a line (spec § 1): they go from the last token of the line, and
    // a token that held nothing else goes with them. Only the character the renderer strips
    // counts, and only there, so any other change of the text is still seen.
    private static void DropTheSpacesThatEndADocCommentLine(
        List<(SyntaxKind Kind, string Text)> tokens)
    {
        while (tokens.Count > 0
            && tokens[^1].Kind == SyntaxKind.XmlTextLiteralToken)
        {
            var text
                = tokens[^1]
                    .Text
                    .TrimEnd(' ');

            if (text.Length > 0)
            {
                tokens[^1]
                    = (SyntaxKind.XmlTextLiteralToken,
                       text);

                return;
            }

            tokens.RemoveAt(
                tokens.Count - 1);
        }
    }

    // Bodies are compared with their whitespace collapsed: the renderer may re-indent a
    // comment, never drop one.
    private static RoundTripFailure? CommentFailure(
        SyntaxTree formattedTree,
        SyntaxTree originalTree)
    {
        var original
            = SignificantTrivia(originalTree);

        var formatted
            = SignificantTrivia(formattedTree);

        var reason
            = CommentFailureReason(
                formatted,
                original);

        if (reason is null)
        {
            return null;
        }

        var (fault,
             trivia)
            = FaultIn(
                formatted,
                original);

        return new RoundTripFailure(
            reason,
            fault,
            trivia);
    }

    private static List<(string Body, SyntaxTrivia Trivia)> SignificantTrivia(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetRoot()
            .DescendantTrivia(descendIntoTrivia: true)
            .Where(IsSignificant)
            .Select(
                static trivia => (BodyOf(trivia),
                                  trivia))
            .ToList();

    private static string? CommentFailureReason(
        List<(string Body, SyntaxTrivia Trivia)> formatted,
        List<(string Body, SyntaxTrivia Trivia)> original)
    {
        if (original.Count != formatted.Count)
        {
            return $"trivia count changed: {original.Count} → {formatted.Count}";
        }

        for (int index = 0;
             index < original.Count;
             index++)
        {
            if (original[index].Body != formatted[index].Body)
            {
                return $"trivia body changed: '{Shown(
                    original[index].Body)}' → '{Shown(formatted[index].Body)}'";
            }
        }

        return null;
    }

    // A disabled text's line breaks, written out so a failure reason stays on one line.
    private static string Shown(
        string body)
        => body.Replace(
            "\n",
            "\\n");

    // Which comment or directive of the original the two lists differ over, and how. The
    // renderer keeps their order, so the lists are walked side by side: the first original
    // one the output does not hold in its turn is the one a message should name.
    private static (CommentFault Fault, SyntaxTrivia Trivia) FaultIn(
        List<(string Body, SyntaxTrivia Trivia)> formatted,
        List<(string Body, SyntaxTrivia Trivia)> original)
    {
        // How many more times the output holds each body than the original does.
        Dictionary<string, int> surplus
            = new(StringComparer.Ordinal);

        foreach (var (body, _) in formatted)
        {
            surplus[body]
                = surplus.GetValueOrDefault(body)
                + 1;
        }

        foreach (var (body, _) in original)
        {
            surplus[body]
                = surplus.GetValueOrDefault(body)
                - 1;
        }

        var anyLost
            = surplus
                .Values
                .Any(
                    count => count < 0);

        var anyRepeated
            = surplus
                .Values
                .Any(
                    count => count > 0);

        if (!anyLost && !anyRepeated)
        {
            // The same comments in another order: the first that is out of its turn.
            return (CommentFault.Moved,
                    original[
                        Enumerable.Range(
                            0,
                            original.Count)
                            .First(
                                index => original[index].Body
                                    != formatted[index].Body)]
                        .Trivia);
        }

        var formattedIndex
            = 0;

        for (var index = 0;
             index < original.Count;
             index++)
        {
            var body
                = original[index].Body;

            var inItsPlace
                = formattedIndex < formatted.Count
                ? formatted[formattedIndex].Body
                : null;

            if (inItsPlace == body)
            {
                formattedIndex++;

                continue;
            }

            var isCopyInItsPlace
                = inItsPlace is not null
                && surplus[inItsPlace] > 0;

            if (surplus[body] < 0)
            {
                // Missing from the output; with another text where it stood, changed.
                return (isCopyInItsPlace
                            ? CommentFault.Changed
                            : CommentFault.Lost,
                        original[index].Trivia);
            }

            if (isCopyInItsPlace)
            {
                return (CommentFault.Repeated,
                        RepeatedIn(
                            inItsPlace!,
                            index,
                            original));
            }
        }

        // Every original one had its turn: what is left of the output is a copy.
        if (formattedIndex < formatted.Count
            && surplus[formatted[formattedIndex].Body] > 0
            && original.Any(
                item => item.Body == formatted[formattedIndex].Body))
        {
            return (CommentFault.Repeated,
                    RepeatedIn(
                        formatted[formattedIndex].Body,
                        original.Count,
                        original));
        }

        // An order the walk cannot follow: the first original one the output holds less
        // often is named as lost.
        var firstLost
            = original.FindIndex(
                item => surplus[item.Body] < 0);

        return firstLost < 0
            ? (CommentFault.None,
               default)
            : (CommentFault.Lost,
               original[firstLost].Trivia);
    }

    // The original comment the output's extra `body` is a copy of: the nearest one before
    // `index`, where the copy stands, or else the first one after it.
    private static SyntaxTrivia RepeatedIn(
        string body,
        int index,
        List<(string Body, SyntaxTrivia Trivia)> original)
    {
        for (var before
                 = Math.Min(
                     index,
                     original.Count)
                 - 1;
             before >= 0;
             before--)
        {
            if (original[before].Body == body)
            {
                return original[before].Trivia;
            }
        }

        return original
            .FirstOrDefault(
                item => item.Body == body)
            .Trivia;
    }

    /// <summary>
    /// True when <paramref name="formattedSource"/> parses without errors with
    /// <paramref name="originalTree"/>'s token stream and every comment and directive of it.
    /// </summary>
    public static bool IsSafe(
        out string? failureReason,
        string formattedSource,
        SyntaxTree originalTree,
        CSharpParseOptions? parseOptions = null)
    {
        failureReason
            = Failure(
                formattedSource,
                originalTree,
                parseOptions)
                ?.Reason;

        return failureReason is null;
    }

    public static bool IsSafe(
        out string? failureReason,
        string formattedSource,
        string originalSource)
        => IsSafe(
            out failureReason,
            formattedSource,
            CSharpSyntaxTree.ParseText(originalSource));

    // What csf must preserve: everything but the whitespace and line breaks it lays out.
    internal static bool IsSignificant(
        SyntaxTrivia trivia)
        => trivia.Kind() is not (SyntaxKind.WhitespaceTrivia
        or SyntaxKind.EndOfLineTrivia);
}
