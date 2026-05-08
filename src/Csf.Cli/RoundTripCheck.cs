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
    /// produces a tree structurally equivalent to <paramref name="originalSource"/>'s tree
    /// (ignoring whitespace / trivia).
    /// </summary>
    public static bool IsSafe(string originalSource, string formattedSource, out string? failureReason)
    {
        var originalTree = CSharpSyntaxTree.ParseText(originalSource);
        var formattedTree = CSharpSyntaxTree.ParseText(formattedSource);

        var formattedDiagnostics = formattedTree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (formattedDiagnostics.Count != 0)
        {
            failureReason = $"output has {formattedDiagnostics.Count} parse errors; first: {formattedDiagnostics[0]}";
            return false;
        }

        var originalNormalized = originalTree.GetRoot().NormalizeWhitespace().ToFullString();
        var formattedNormalized = formattedTree.GetRoot().NormalizeWhitespace().ToFullString();

        if (originalNormalized != formattedNormalized)
        {
            failureReason = "structurally not equivalent to input";
            return false;
        }

        failureReason = null;
        return true;
    }
}
