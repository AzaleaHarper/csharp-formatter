using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Cli;

/// <summary>
/// The post-render safety check (spec § 8): re-parse the formatter's output and verify
/// it has the same token sequence as the input AND preserves every comment /
/// preprocessor directive. If either invariant is violated, the formatter mangled the
/// code and we MUST revert to the original input.
/// </summary>
/// <remarks>
/// <para>
/// SCOPE OF THE CHECK. The check enforces TWO invariants:
/// </para>
/// <list type="number">
///   <item>
///     <b>Token-stream equivalence.</b> The formatted tree's tokens (kind, text,
///     order) must match the input's. C# parses are unambiguous: identical
///     token streams mean identical semantics. A parameter-reorder pass that
///     rewrote a declaration but missed its call site produces a different
///     token stream and fails here.
///   </item>
///   <item>
///     <b>Comment / directive preservation.</b> Every <c>//</c>,
///     <c>/* */</c>, <c>#region</c>, <c>#if</c>, etc. trivia must appear in the
///     output with the same body text (whitespace-collapsed). Whitespace-only
///     differences (per-line indent, trailing space) are tolerated because the
///     spec § 4.1 mandates them. A dropped comment fails here. Disabled text
///     (the code of an inactive <c>#if</c> branch) must match byte for byte:
///     csf never reformats it (spec § 4.14), and it may hold a string literal
///     whose value would change in the build where the branch is active.
///   </item>
/// </list>
/// <para>
/// HISTORICAL NOTE. Earlier iterations used
/// <see cref="SyntaxNode.NormalizeWhitespace"/> + byte-equality, which rejected
/// the spec-mandated trailing-whitespace strip inside comment trivia and any
/// continuation-line indent change inside a multi-line expression — both
/// changes the renderer is allowed to make per the spec. Roslyn's
/// <see cref="SyntaxNodeExtensions.IsEquivalentTo"/> was also tried but proved
/// pickier than necessary (it considers internal node identity differences that
/// don't affect semantics). The two-invariant model is stricter where it
/// matters (token order) and lenient where the spec permits.
/// </para>
/// </remarks>
public static partial class RoundTripCheck
{
    /// <summary>
    /// Test-only seam: when set on the calling async flow, the tree-based
    /// <c>IsSafe</c> fails with this reason instead of checking, so a test can drive the
    /// CLI's round-trip failure paths without a layout bug to lean on. Async-local, not a
    /// plain static, so a test's forced failure never reaches a run on another flow (the
    /// test collections run in parallel). Null in production: one read and a null check.
    /// </summary>
    internal static readonly AsyncLocal<string?> ForcedFailureReasonForTesting
        = new();

    /// <summary>
    /// Returns <c>true</c> when <paramref name="formattedSource"/> parses without
    /// errors AND its token stream equals <paramref name="originalTree"/>'s AND
    /// every comment / preprocessor directive is preserved (modulo whitespace
    /// differences the spec allows).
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
        // #if branch (spec § 4.14) defines symbols, and the rewritten tree it is compared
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
            = formattedTree
                .GetDiagnostics()
                .Where(
                    diagnostic =>
                        diagnostic.Severity == DiagnosticSeverity.Error)
                .ToList();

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

    // Compares the two trees' descendant token streams: same count, same Kind,
    // same Text in order. C# parses are unambiguous, so an identical token
    // stream means identical semantics. End-of-file tokens (which a re-parse
    // adds at any non-empty input) are ignored.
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

    // Compares the two trees' significant trivia: every // and /* */ comment, and
    // every preprocessor directive. Counts must match; each body, with all
    // whitespace runs collapsed to a single space, must compare equal. A dropped
    // comment fails. A reflowed comment (different indent / line-break position)
    // passes — the renderer is allowed to relayout trivia.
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

    // Significant = anything csf must preserve verbatim (modulo spec-allowed
    // whitespace changes). Excludes pure-whitespace and line-terminator trivia,
    // which the renderer freely reflows.
    private static bool IsSignificant(
        SyntaxTrivia trivia)
        => trivia
            .Kind() is not (SyntaxKind.WhitespaceTrivia
                or SyntaxKind.EndOfLineTrivia);

    // Collapses every whitespace run to a single space and trims. This lets
    // comment continuation indents and trailing-space strips slip past without
    // failing the check — the spec mandates per-line trailing strip and the
    // renderer is allowed to reflow trivia layout.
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

    /// <summary>
    /// Convenience overload for callers that only have source text. Parses
    /// <paramref name="originalSource"/> and delegates to the tree-based overload.
    /// </summary>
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
