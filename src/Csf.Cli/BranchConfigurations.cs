using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

/// <summary>
/// The preprocessor symbol sets csf formats a file under, after the default configuration
/// (no symbols defined), so that every <c>#if</c> / <c>#elif</c> / <c>#else</c> branch is
/// formatted (spec § 4.14): each set turns on at least one branch that the default
/// configuration and the sets before it leave off. A branch no set can turn on
/// (<c>#if false</c>, <c>#if A &amp;&amp; !A</c>) is left as written.
/// </summary>
/// <remarks>
/// The symbols are the names the file's own conditions use. Sets are tried by size, the
/// fewest symbols first, then in name order, so the result is the same on every run and
/// a branch is formatted under the smallest set that turns it on. Up to
/// <see cref="ExhaustiveLimit"/> symbols every set is tried; past that only sets of up to
/// <see cref="LargeFileSetSize"/> symbols are.
/// </remarks>
internal static class BranchConfigurations
{
    private const int ExhaustiveLimit
        = 16;

    private const int LargeFileSetSize
        = 3;

    public static IReadOnlyList<IReadOnlyList<string>> For(
        SyntaxNode root)
    {
        // Most files have no directive at all: a flag on the root says so, with no walk.
        if (!root
            .ContainsDirectives)
        {
            return [];
        }

        if (!TryReadBranches(out var branches, root)
            || branches.Count == 0)
        {
            return [];
        }

        var symbols
            = branches
                .SelectMany(branch => branch.Symbols)
                .Distinct(
                    StringComparer.Ordinal)
                .Order(
                    StringComparer.Ordinal)
                .ToList();

        var covered
            = branches
                .Select(
                    branch =>
                        branch
                            .IsActive(
                                new HashSet<string>(
                                    StringComparer.Ordinal)))
                .ToArray();

        List<IReadOnlyList<string>> sets
            = new();

        foreach (var set in SetsBySize(symbols))
        {
            if (covered.All(isCovered => isCovered))
            {
                break;
            }

            HashSet<string> defined
                = new(
                    set,
                    StringComparer.Ordinal);

            var turnsOnNew
                = false;

            for (
                var index = 0;
                index < branches.Count;
                index++)
            {
                if (!covered[index]
                    && branches[index]
                        .IsActive(
                            defined))
                {
                    covered[index]
                        = true;

                    turnsOnNew
                        = true;
                }
            }

            if (turnsOnNew)
            {
                sets
                    .Add(
                        set);
            }
        }

        return sets;
    }

    /// <summary>
    /// Reads the file's conditional directives into branches, nested ones included (Roslyn
    /// parses a directive inside a branch that is off as a directive, not as disabled
    /// text). False when they do not pair up, as in a file with a stray <c>#endif</c>.
    /// </summary>
    private static bool TryReadBranches(
        out List<Branch> branches,
        SyntaxNode root)
    {
        branches
            = new();

        Stack<(List<ExpressionSyntax> Conditions, Branch? Parent)> chains
            = new();

        Branch? current
            = null;

        foreach (var directive in root
                .DescendantTrivia(
                    descendIntoTrivia: true)
                .Select(trivia => trivia.GetStructure())
                .OfType<DirectiveTriviaSyntax>())
        {
            switch (directive)
            {
                case IfDirectiveTriviaSyntax ifDirective:
                {
                    chains
                        .Push(
                            (
                                [
                                    ifDirective
                                        .Condition
                                ],
                                current));

                    current
                        = new Branch(
                            ifDirective.Condition,
                            current,
                            []);

                    branches
                        .Add(
                            current);

                    break;
                }
                case ElifDirectiveTriviaSyntax elifDirective:
                {
                    if (chains.Count == 0)
                    {
                        return false;
                    }

                    var elifChain
                        = chains
                            .Peek();

                    current
                        = new Branch(
                            elifDirective.Condition,
                            elifChain.Parent,
                            [
                                ..elifChain
                                    .Conditions
                            ]);

                    elifChain
                        .Conditions
                        .Add(
                            elifDirective.Condition);

                    branches
                        .Add(
                            current);

                    break;
                }
                case ElseDirectiveTriviaSyntax:
                {
                    if (chains.Count == 0)
                    {
                        return false;
                    }

                    var elseChain
                        = chains
                            .Peek();

                    current
                        = new Branch(
                            null,
                            elseChain.Parent,
                            [
                                ..elseChain
                                    .Conditions
                            ]);

                    branches
                        .Add(
                            current);

                    break;
                }
                case EndIfDirectiveTriviaSyntax:
                {
                    if (chains.Count == 0)
                    {
                        return false;
                    }

                    current
                        = chains
                            .Pop()
                            .Parent;

                    break;
                }
            }
        }

        return chains.Count == 0;
    }

    private static IEnumerable<IReadOnlyList<string>> SetsBySize(
        List<string> symbols)
    {
        var largest
            = symbols.Count <= ExhaustiveLimit
                ? symbols
                    .Count
                : LargeFileSetSize;

        for (
            var size = 1;
            size <= largest;
            size++)
        {
            foreach (var set in SetsOfSize(0, size, symbols))
            {
                yield return set;
            }
        }
    }

    private static IEnumerable<IReadOnlyList<string>> SetsOfSize(
        int from,
        int size,
        List<string> symbols)
    {
        if (size == 0)
        {
            yield return [];

            yield break;
        }

        for (
            var index = from;
            index
                <= symbols.Count - size;
            index++)
        {
            foreach (var rest in SetsOfSize(index + 1, size - 1, symbols))
            {
                yield return [symbols[index], ..rest];
            }
        }
    }

    /// <summary>
    /// One branch: on when its enclosing branch is on (or it has none), no earlier
    /// condition of its chain holds, and its own condition holds (an <c>#else</c> has
    /// none).
    /// </summary>
    private sealed record Branch(
        ExpressionSyntax? Condition,
        Branch? Parent,
        IReadOnlyList<ExpressionSyntax> EarlierConditions)
    {
        public IEnumerable<string> Symbols
            => EarlierConditions
                .Append(
                    Condition)
                .OfType<ExpressionSyntax>()
                .SelectMany(
                    condition =>
                        condition
                            .DescendantNodesAndSelf()
                            .OfType<IdentifierNameSyntax>())
                .Select(
                    identifier =>
                        identifier
                            .Identifier
                            .ValueText);

        public bool IsActive(
            HashSet<string> defined)
            => (Parent is null || Parent.IsActive(defined))
                && !EarlierConditions
                    .Any(condition => Holds(condition, defined))
                && (Condition is null || Holds(Condition, defined));

        private static bool Holds(
            ExpressionSyntax condition,
            HashSet<string> defined)
            => condition switch
            {
                IdentifierNameSyntax identifier =>
                    defined
                        .Contains(
                            identifier
                                .Identifier
                                .ValueText),
                LiteralExpressionSyntax literal =>
                    literal
                        .IsKind(
                            SyntaxKind.TrueLiteralExpression),
                PrefixUnaryExpressionSyntax prefixUnary
                    when prefixUnary.IsKind(SyntaxKind.LogicalNotExpression) =>
                        !Holds(
                            prefixUnary.Operand,
                            defined),
                ParenthesizedExpressionSyntax parenthesized => Holds(
                    parenthesized.Expression,
                    defined),
                BinaryExpressionSyntax binary =>
                    binary
                        .Kind() switch
                    {
                        SyntaxKind.EqualsExpression =>
                            Holds(
                                binary.Left,
                                defined)
                                == Holds(
                                    binary.Right,
                                    defined),
                        SyntaxKind.LogicalAndExpression =>
                            Holds(
                                binary.Left,
                                defined)
                            && Holds(
                                binary.Right,
                                defined),
                        SyntaxKind.LogicalOrExpression =>
                            Holds(
                                binary.Left,
                                defined)
                            || Holds(
                                binary.Right,
                                defined),
                        SyntaxKind.NotEqualsExpression =>
                            Holds(
                                binary.Left,
                                defined)
                                != Holds(
                                    binary.Right,
                                    defined),
                        _ => false,
                    },
                _ => false,
            };
    }
}
