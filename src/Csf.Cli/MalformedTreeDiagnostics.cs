using System.Collections.Frozen;
using Microsoft.CodeAnalysis;

namespace Csf.Cli;

/// <summary>
/// The diagnostics that mean a syntax tree is malformed (spec § 14: a file with an <c>#error</c> directive is formatted like any other).
/// Error severity alone is not the test: Roslyn reports <c>#error text</c> as an error
/// (CS1029) although the tree it sits in is complete, and a file kept on purpose behind
/// <c>#error not yet ported</c> is as formattable as any other.
/// </summary>
internal static class MalformedTreeDiagnostics
{
    /// <summary>
    /// Error-severity syntax diagnostics a complete, well-formed tree carries: the
    /// directive's message, not a defect in the directive or the code around it. Every
    /// other preprocessor directive was tried against Roslyn before this list was drawn up:
    /// <c>#warning</c> (CS1030) and every <c>#pragma</c> misuse (CS1633, CS1634, CS1695,
    /// CS1696) are warnings and pass the gate already; a bad <c>#line</c> (CS1576), a bad
    /// <c>#nullable</c> (CS8637), a late <c>#define</c> (CS1032), an unknown directive
    /// (CS1024), a stray <c>#endif</c> (CS1028) and an unterminated <c>#if</c> or
    /// <c>#region</c> (CS1027, CS1038) are errors, but each one is a mistake the compiler
    /// rejects, and the first two leave missing tokens in the tree, so they stay parse
    /// errors. Add an id here only with the same proof: a complete tree, no missing or
    /// skipped tokens, and a construct an author writes on purpose.
    /// </summary>
    private static readonly FrozenSet<string> DirectiveMessageErrorIds
        = FrozenSet
            .ToFrozenSet(
                [
                    "CS1029",
                ],
                StringComparer.Ordinal);

    public static bool AnyIn(
        SyntaxTree syntaxTree,
        CancellationToken cancellationToken = default)
        => syntaxTree
            .GetDiagnostics(
                cancellationToken)
            .Any(
                Marks);

    public static List<Diagnostic> In(
        SyntaxTree syntaxTree,
        CancellationToken cancellationToken = default)
        => syntaxTree
            .GetDiagnostics(
                cancellationToken)
            .Where(
                Marks)
            .ToList();

    public static bool Marks(
        Diagnostic diagnostic)
        => diagnostic.Severity == DiagnosticSeverity.Error
            && !DirectiveMessageErrorIds
                .Contains(
                    diagnostic
                        .Id);
}
