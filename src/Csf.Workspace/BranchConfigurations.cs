using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Csf.Workspace;

/// <summary>
/// The preprocessor symbol sets that turn on the <c>#if</c> / <c>#elif</c> / <c>#else</c>
/// branches a file's compilations leave off: csf formats a file under each after the default
/// configuration (no symbols defined), so that every branch is formatted (spec § 14), and
/// the parameter reorder binds the code no compilation compiles under them (#308). Each set
/// turns on at least one branch that the configurations given and the sets before it leave
/// off. A branch no set can turn on (<c>#if false</c>, <c>#if A &amp;&amp; !A</c>) is left as
/// written.
/// </summary>
/// <remarks>
/// A set is the first configuration's symbols with some of the names the file's own
/// conditions use switched: defined ones undefined, the others defined. Switches are tried
/// by size, the fewest names first, then in name order, so the result is the same on every
/// run and a branch is turned on by the smallest change that does it. Up to
/// <see cref="ExhaustiveLimit"/> names every switch is tried; past that only switches of up
/// to <see cref="LargeFileSetSize"/> names are.
/// </remarks>
internal static class BranchConfigurations
{
    private const int ExhaustiveLimit
        = 16;

    private const int LargeFileSetSize
        = 3;

    /// <summary>The sets for a file read with no symbols defined.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> For(
        SyntaxNode root)
        => For(
            root,
            [
                new HashSet<string>(
                    StringComparer.Ordinal)
            ]);

    /// <summary>
    /// The sets for a file each of whose compilations defines one of
    /// <paramref name="compiledUnder"/>; the sets change the first.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> For(
        SyntaxNode root,
        IReadOnlyList<IReadOnlySet<string>> compiledUnder)
    {
        // Most files have no directive at all: a flag on the root says so, with no walk.
        if (!root
            .ContainsDirectives)
        {
            return [];
        }

        if (!TryReadBranches(
            out var branches,
            root)
            || branches.Count == 0)
        {
            return [];
        }

        var symbols
            = branches
                .SelectMany(
                    branch => branch
                        .Symbols)
                .Distinct(
                    StringComparer.Ordinal)
                .Order(
                    StringComparer.Ordinal)
                .ToList();

        var covered
            = branches
                .Select(
                    branch => compiledUnder
                        .Any(
                            branch
                                .IsActive))
                .ToArray();

        List<IReadOnlyList<string>> sets
            = new();

        foreach (var switched in SetsBySize(
            symbols))
        {
            if (covered
                .All(
                    isCovered => isCovered))
            {
                break;
            }

            HashSet<string> defined
                = new(
                    compiledUnder[0],
                    StringComparer.Ordinal);

            defined
                .SymmetricExceptWith(
                    switched);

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
                        defined
                            .Order(
                                StringComparer.Ordinal)
                            .ToList());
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
            .Select(
                trivia => trivia
                    .GetStructure())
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
                            ifDirective
                                .Condition,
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
                            elifDirective
                                .Condition,
                            elifChain
                                .Parent,
                            [
                                ..elifChain
                                    .Conditions
                            ]);

                    elifChain
                        .Conditions
                        .Add(
                            elifDirective
                                .Condition);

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
                            elseChain
                                .Parent,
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
            foreach (var set in SetsOfSize(
                0,
                size,
                symbols))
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
            foreach (var rest in SetsOfSize(
                index + 1,
                size - 1,
                symbols))
            {
                yield return [
                    symbols[index],
                    ..rest
                ];
            }
        }
    }

    /// <summary>
    /// The file's branches, nested ones included: the symbols each one's chain names up to it,
    /// and the code between its directive and the next of its chain. Null when the directives
    /// do not pair up.
    /// </summary>
    public static IReadOnlyList<ConditionalRegion>? Regions(
        SyntaxNode root)
    {
        if (!root
            .ContainsDirectives)
        {
            return [];
        }

        List<ConditionalRegion> regions
            = new();

        // Per open chain: the conditions so far, and where its current branch's code starts.
        Stack<(List<ExpressionSyntax> Conditions, int Start)> chains
            = new();

        foreach (var directive in root
            .DescendantTrivia(
                descendIntoTrivia: true)
            .Select(
                trivia => trivia
                    .GetStructure())
            .OfType<DirectiveTriviaSyntax>())
        {
            ExpressionSyntax? condition
                = directive switch
                {
                    IfDirectiveTriviaSyntax ifDirective => ifDirective
                        .Condition,
                    ElifDirectiveTriviaSyntax elifDirective => elifDirective
                        .Condition,
                    _ => null,
                };

            if (directive is IfDirectiveTriviaSyntax)
            {
                chains
                    .Push(
                        (
                            [
                                condition!
                            ],
                            directive
                                .FullSpan
                                .End));

                continue;
            }

            if (directive is not (ElifDirectiveTriviaSyntax
                or ElseDirectiveTriviaSyntax
                or EndIfDirectiveTriviaSyntax))
            {
                continue;
            }

            if (chains.Count == 0)
            {
                return null;
            }

            var (
                conditions,
                start)
                = chains
                    .Pop();

            regions
                .Add(
                    new ConditionalRegion(
                        SymbolsNamedBy(
                            conditions),
                        TextSpan
                            .FromBounds(
                                start,
                                directive
                                    .FullSpan
                                    .Start)));

            if (directive is EndIfDirectiveTriviaSyntax)
            {
                continue;
            }

            if (condition is not null)
            {
                conditions
                    .Add(
                        condition);
            }

            chains
                .Push(
                    (
                        conditions,
                        directive
                            .FullSpan
                            .End));
        }

        return chains.Count == 0
            ? regions
            : null;
    }

    private static List<string> SymbolsNamedBy(
        IEnumerable<ExpressionSyntax> conditions)
        => conditions
            .SelectMany(
                condition => condition
                    .DescendantNodesAndSelf()
                    .OfType<IdentifierNameSyntax>())
            .Select(
                identifier => identifier
                    .Identifier
                    .ValueText)
            .Distinct(
                StringComparer.Ordinal)
            .Order(
                StringComparer.Ordinal)
            .ToList();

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
                    condition => condition
                        .DescendantNodesAndSelf()
                        .OfType<IdentifierNameSyntax>())
                .Select(
                    identifier => identifier
                        .Identifier
                        .ValueText);

        public bool IsActive(
            IReadOnlySet<string> defined)
            => (Parent is null
                || Parent
                    .IsActive(
                        defined))
                && !EarlierConditions
                    .Any(
                        condition => Holds(
                            condition,
                            defined))
                && (Condition is null
                    || Holds(
                        Condition,
                        defined));

        private static bool Holds(
            ExpressionSyntax condition,
            IReadOnlySet<string> defined)
            => condition switch
            {
                IdentifierNameSyntax identifier => defined
                    .Contains(
                        identifier
                            .Identifier
                            .ValueText),
                LiteralExpressionSyntax literal => literal
                    .IsKind(
                        SyntaxKind.TrueLiteralExpression),
                PrefixUnaryExpressionSyntax prefixUnary
                    when prefixUnary
                        .IsKind(
                            SyntaxKind.LogicalNotExpression)
                    => !Holds(
                        prefixUnary
                            .Operand,
                        defined),
                ParenthesizedExpressionSyntax parenthesized => Holds(
                    parenthesized
                        .Expression,
                    defined),
                BinaryExpressionSyntax binary => binary
                    .Kind() switch
                {
                    SyntaxKind.EqualsExpression => Holds(
                        binary
                            .Left,
                        defined)
                        == Holds(
                            binary
                                .Right,
                            defined),
                    SyntaxKind.LogicalAndExpression => Holds(
                        binary
                            .Left,
                        defined)
                        && Holds(
                            binary
                                .Right,
                            defined),
                    SyntaxKind.LogicalOrExpression => Holds(
                        binary
                            .Left,
                        defined)
                        || Holds(
                            binary
                                .Right,
                            defined),
                    SyntaxKind.NotEqualsExpression => Holds(
                        binary
                            .Left,
                        defined)
                        != Holds(
                            binary
                                .Right,
                            defined),
                    _ => false,
                },
                _ => false,
            };
    }
}

/// <summary>
/// One <c>#if</c>, <c>#elif</c> or <c>#else</c> branch of a file.
/// </summary>
/// <param name="Symbols">The symbols its condition and the earlier ones of its chain name.</param>
/// <param name="Code">The code from the end of its directive to the next directive of its chain.</param>
internal sealed record ConditionalRegion(
    IReadOnlyList<string> Symbols,
    TextSpan Code);
