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
/// and strips trailing whitespace (spec § 1). Disabled text (an inactive <c>#if</c> branch)
/// must match byte for byte: csf never reformats it (spec § 14), and it may hold a string
/// literal whose value would change in the build where the branch is active.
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
    /// True when <paramref name="formattedSource"/> parses without errors with
    /// <paramref name="originalTree"/>'s token stream and every comment and directive of it.
    /// </summary>
    public static bool IsSafe(
        out string? failureReason,
        string formattedSource,
        SyntaxTree originalTree,
        CSharpParseOptions? parseOptions = null)
    {
        if (ForcedFailureReasonForTesting
                .Value is { } forcedFailureReason)
        {
            failureReason
                = forcedFailureReason;

            return false;
        }

        // The output is parsed in the configuration the original was: a pass formatting an
        // #if branch (spec § 14) defines symbols, and the rewritten tree it is compared
        // with no longer carries its parse options.
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    formattedSource,
                    parseOptions);

        if (HasParseErrors(out failureReason, syntaxTree))
        {
            return false;
        }

        if (!TokenStreamsMatch(
            out failureReason,
            syntaxTree,
            originalTree))
        {
            return false;
        }

        if (!CommentsAndDirectivesPreserved(
            out failureReason,
            syntaxTree,
            originalTree))
        {
            return false;
        }

        failureReason
            = null;

        return true;
    }

    private static bool HasParseErrors(
        out string? failureReason,
        SyntaxTree formattedTree)
    {
        var diagnostics
            = MalformedTreeDiagnostics
                .In(
                    formattedTree);

        if (diagnostics.Count == 0)
        {
            failureReason
                = null;

            return false;
        }

        failureReason
            = $"output has {diagnostics
                .Count} parse errors; first: {diagnostics[0]}";

        return true;
    }

    // End-of-file tokens are left out: a reparse adds one to any non-empty input.
    private static bool TokenStreamsMatch(
        out string? failureReason,
        SyntaxTree formattedTree,
        SyntaxTree originalTree)
    {
        var originalTokens
            = SignificantTokens(
                originalTree);

        var formattedTokens
            = SignificantTokens(
                formattedTree);

        if (originalTokens.Count != formattedTokens.Count)
        {
            failureReason
                = $"token count changed: {originalTokens
                    .Count} → {formattedTokens
                    .Count}";

            return false;
        }

        for (
            int index = 0;
            index < originalTokens.Count;
            index++)
        {
            var originalToken
                = originalTokens[index];

            var formattedToken
                = formattedTokens[index];

            if (!formattedToken
                    .IsKind(
                        originalToken.Kind())
                || originalToken.Text != formattedToken.Text)
            {
                failureReason
                    = $"token #{index} changed: {originalToken
                        .Kind()}/'{originalToken
                        .Text}' → {formattedToken
                        .Kind()}/'{formattedToken
                        .Text}'";

                return false;
            }
        }

        failureReason
            = null;

        return true;
    }

    private static List<SyntaxToken> SignificantTokens(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetRoot()
            .DescendantTokens(
                descendIntoTrivia: true)
            .Where(
                token =>
                    !token
                        .IsKind(
                            SyntaxKind.EndOfFileToken))
            .ToList();

    // Bodies are compared with their whitespace collapsed: the renderer may re-indent a
    // comment, never drop one.
    private static bool CommentsAndDirectivesPreserved(
        out string? failureReason,
        SyntaxTree formattedTree,
        SyntaxTree originalTree)
    {
        var originalBodies
            = SignificantTriviaBodies(
                originalTree);

        var formattedBodies
            = SignificantTriviaBodies(
                formattedTree);

        if (originalBodies.Count != formattedBodies.Count)
        {
            failureReason
                = $"trivia count changed: {originalBodies
                    .Count} → {formattedBodies
                    .Count}";

            return false;
        }

        for (
            int index = 0;
            index < originalBodies.Count;
            index++)
        {
            if (originalBodies[index] != formattedBodies[index])
            {
                failureReason
                    = $"trivia body changed: '{Shown(
                        originalBodies[index])}' → '{Shown(
                        formattedBodies[index])}'";

                return false;
            }
        }

        failureReason
            = null;

        return true;
    }

    private static List<string> SignificantTriviaBodies(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetRoot()
            .DescendantTrivia(
                descendIntoTrivia: true)
            .Where(
                IsSignificant)
            .Select(
                static trivia =>
                    trivia
                        .IsKind(
                            SyntaxKind.DisabledTextTrivia)
                        ? trivia
                            .ToFullString()
                        : CollapseWhitespace(
                            trivia.ToFullString()))
            .ToList();

    // What csf must preserve: everything but the whitespace and line breaks it lays out.
    private static bool IsSignificant(
        SyntaxTrivia trivia)
        => trivia
            .Kind() is not (SyntaxKind.WhitespaceTrivia
                or SyntaxKind.EndOfLineTrivia);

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

    // A disabled text's line breaks, written out so a failure reason stays on one line.
    private static string Shown(
        string body)
        => body
            .Replace(
                "\n",
                "\\n");

    public static bool IsSafe(
        out string? failureReason,
        string formattedSource,
        string originalSource)
        => IsSafe(
            out failureReason,
            formattedSource,
            CSharpSyntaxTree
                .ParseText(
                    originalSource));
}
