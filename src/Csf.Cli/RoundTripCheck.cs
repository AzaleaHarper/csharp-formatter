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

        var originalNormalized
            = originalTree
                .GetRoot()
                .NormalizeWhitespace()
                .ToFullString();

        var formattedNormalized
            = syntaxTree
                .GetRoot()
                .NormalizeWhitespace()
                .ToFullString();

        if (originalNormalized != formattedNormalized)
        {
            failureReason = "structurally not equivalent to input";

            return false;
        }

        failureReason = null;

        return true;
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
