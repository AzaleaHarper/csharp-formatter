using Microsoft.CodeAnalysis;

namespace Csf.Workspace;

/// <summary>
/// The one definition of a parse-broken tree that every workspace pass shares: a tree
/// with any diagnostic of severity Error. Such a tree cannot be rewritten soundly; the
/// per-file pipeline reports its parse error.
/// </summary>
internal static class SyntaxTreeErrors
{
    public static bool HasError(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetDiagnostics()
            .Any(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
}
