using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

/// <summary>
/// Whether a file with <c>#if</c> branches is still the same code under each symbol set its
/// source parses with (spec § 14). The round-trip check compares one configuration's output
/// with that configuration's rewritten tree; this compares the other ones with the source.
/// </summary>
internal static class BranchCheck
{
    /// <summary>
    /// The symbols of the first configuration whose code <paramref name="formatted"/> breaks or
    /// moves to another branch; null when there is none.
    /// </summary>
    public static string? Broken(
        string formatted,
        IReadOnlyList<CSharpParseOptions> configurations,
        string source,
        CancellationToken cancellationToken)
    {
        foreach (var configuration in configurations)
        {
            var before
                = CSharpSyntaxTree.ParseText(
                    source,
                    configuration,
                    cancellationToken: cancellationToken);

            if (MalformedTreeDiagnostics.AnyIn(
                before,
                cancellationToken))
            {
                continue;
            }

            var after
                = CSharpSyntaxTree.ParseText(
                    formatted,
                    configuration,
                    cancellationToken: cancellationToken);

            if (MalformedTreeDiagnostics.AnyIn(
                after,
                cancellationToken)
                || CodeChangedBranch(
                    after.GetRoot(cancellationToken),
                    before.GetRoot(cancellationToken)))
            {
                var symbols
                    = string.Join(
                        ", ",
                        configuration.PreprocessorSymbolNames);

                return symbols.Length == 0
                    ? "no symbols"
                    : symbols;
            }
        }

        return null;
    }

    /// <summary>
    /// True when a rewrite emptied a branch, or carried a name into one or out of it. A rewrite
    /// may drop a name (an unused <c>using</c>), repeat one (a split declaration's type) or bring
    /// a new one; a name the configuration has lost and the file still holds, or holds as often
    /// as before, has moved.
    /// </summary>
    internal static bool CodeChangedBranch(
        SyntaxNode after,
        SyntaxNode before)
    {
        if (EmptyBranches(after)
            > EmptyBranches(before))
        {
            return true;
        }

        var (compiledAfter,
             offAfter)
            = NamesIn(after);

        var (compiledBefore,
             offBefore)
            = NamesIn(before);

        return compiledBefore
            .Keys
            .Union(compiledAfter.Keys)
            .Any(
                name =>
                {
                    var (nowOn,
                         nowOff)
                        = (compiledAfter.GetValueOrDefault(name),
                           offAfter.GetValueOrDefault(name));

                    var (wasOn,
                         wasOff)
                        = (compiledBefore.GetValueOrDefault(name),
                           offBefore.GetValueOrDefault(name));

                    return nowOn != wasOn
                        && (nowOn + nowOff
                            == wasOn + wasOff
                            || nowOn == 0
                                && nowOff > 0
                            || wasOn == 0
                                && wasOff > 0);
                });
    }

    // How often each identifier and literal stands in what the configuration compiles, and in the
    // code it leaves off.
    private static (Dictionary<string, int> Compiled, Dictionary<string, int> SwitchedOff) NamesIn(
        SyntaxNode root)
        => (Names(root.DescendantTokens()),
            Names(
                root
                    .DescendantTrivia()
                    .Where(
                        trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    .SelectMany(
                        trivia => SyntaxFactory.ParseTokens(
                            trivia.ToString()))));

    private static Dictionary<string, int> Names(
        IEnumerable<SyntaxToken> tokens)
        => tokens
            .Where(
                token => token.Kind() is SyntaxKind.IdentifierToken
                    or SyntaxKind.NumericLiteralToken
                    or SyntaxKind.StringLiteralToken
                    or SyntaxKind.CharacterLiteralToken)
            .CountBy(
                token => token.Text,
                StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);

    /// <summary>The number of branches that hold nothing at all, whether on or off.</summary>
    internal static int EmptyBranches(
        SyntaxNode root)
    {
        var text
            = root.ToFullString();

        var directives
            = root
                .DescendantTrivia()
                .Where(
                    trivia => trivia
                        .GetStructure() is BranchingDirectiveTriviaSyntax
                        or EndIfDirectiveTriviaSyntax)
                .ToList();

        return directives
            .Zip(
                directives.Skip(1))
            .Count(
                pair => !pair
                    .First
                    .IsKind(SyntaxKind.EndIfDirectiveTrivia)
                    && string.IsNullOrWhiteSpace(
                        text[
                            pair
                                .First
                                .FullSpan
                                .End..pair
                                .Second
                                .FullSpan
                                .Start]));
    }

    /// <summary>
    /// Whether <paramref name="rewritten"/> is <paramref name="source"/>'s code still under every
    /// symbol set that turns one of its branches on.
    /// </summary>
    public static bool KeepsEveryBranch(
        string rewritten,
        string source)
    {
        var branchConfigurations
            = BranchConfigurations.For(
                CSharpSyntaxTree.ParseText(source)
                    .GetRoot());

        return branchConfigurations.Count == 0
            || Broken(
                rewritten,
                [
                    CSharpParseOptions.Default,
                    ..branchConfigurations.Select(
                        symbols => CSharpParseOptions.Default
                            .WithPreprocessorSymbols(symbols)),
                ],
                source,
                CancellationToken.None) is null;
    }
}
