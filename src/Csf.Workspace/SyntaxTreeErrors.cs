using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// Shared parse-error predicate. Every workspace-level pass needs to recognise a
/// parse-broken tree (parameter reorder, member reorder, edit-span extraction) and
/// they all need the same definition: any diagnostic of severity Error.
/// </summary>
internal static class SyntaxTreeErrors
{
    /// <summary>
    /// True when <paramref name="syntaxTree"/> carries any parse diagnostic of
    /// severity <see cref="DiagnosticSeverity.Error"/>. A parse-broken tree cannot
    /// be rewritten soundly; the per-file pipeline reports its parse error.
    /// </summary>
    public static bool HasError(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetDiagnostics()
            .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
