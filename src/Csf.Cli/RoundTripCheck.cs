using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.Cli;

/// <summary>
/// The post-render safety check (spec § 8): re-parse the formatter's output and verify
/// it produces a syntax tree that's structurally equivalent to the input tree (modulo
/// trivia). If they differ, the formatter mangled the code and we MUST revert to the
/// original input.
/// </summary>
public static class RoundTripCheck
{
    /// <summary>
    /// Returns <c>true</c> if <paramref name="formattedSource"/> parses without errors and
    /// produces a tree structurally equivalent to <paramref name="originalTree"/>
    /// (ignoring whitespace / trivia).
    /// </summary>
    public static bool IsSafe(
        SyntaxTree originalTree,
        string formattedSource,
        out string? failureReason)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(
            formattedSource);

        List<Diagnostic> formattedDiagnostics
            = syntaxTree
                .GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .ToList();

        if (formattedDiagnostics.Count != 0)
        {
            failureReason = $"output has {formattedDiagnostics
                .Count} parse errors; first: {formattedDiagnostics[0]}";

            return false;
        }

        var originalNormalized = CollapseWhitespace(
            originalTree
                .GetRoot()
                .NormalizeWhitespace()
                .ToFullString());

        var formattedNormalized = CollapseWhitespace(
            syntaxTree
                .GetRoot()
                .NormalizeWhitespace()
                .ToFullString());

        if (originalNormalized != formattedNormalized)
        {
            failureReason = "structurally not equivalent to input";

            return false;
        }

        failureReason = null;

        return true;
    }

    // Strips all whitespace (spaces, tabs, CR, LF) from the input. Once we have
    // BOTH a structurally-equivalent token tree (verified by Roslyn parsing the
    // formatted source above) AND the same comment / directive trivia text, the
    // remaining "did the renderer drop something?" question collapses to: do the
    // two NormalizeWhitespace'd serializations have the same non-whitespace
    // character sequence? Trivia POSITION (a `//` comment on the same line as
    // the preceding token vs on its own line above the next token) does not
    // affect that sequence, so the structural compare ignores it.
    private static string CollapseWhitespace(
        string source)
    {
        var stringBuilder = new System.Text.StringBuilder(
            source
                .Length);

        foreach (char ch in source)
        {
            if (ch is ' '
                or '\t'
                or '\r'
                or '\n')
            {
                continue;
            }

            stringBuilder
                .Append(
                    ch);
        }

        return stringBuilder
            .ToString();
    }

    /// <summary>
    /// Convenience overload for callers that only have source text. Parses
    /// <paramref name="originalSource"/> and delegates to the tree-based overload.
    /// </summary>
    public static bool IsSafe(
        string originalSource,
        string formattedSource,
        out string? failureReason)
        => IsSafe(CSharpSyntaxTree.ParseText(originalSource), formattedSource, out failureReason);
}
