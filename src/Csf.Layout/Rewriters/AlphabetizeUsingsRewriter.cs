using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Sorts each run of using directives by block (global, plain, static, alias) and
/// alphabetically within a block, <c>System</c> first where configured (spec § 6). A
/// directive never moves between runs.
/// </summary>
public sealed class AlphabetizeUsingsRewriter(
    bool sortSystemDirectivesFirst = true)
    : CSharpSyntaxRewriter
{
    // Shared with UsingsVisitor, whose directive groups key on the same kind.
    internal static int BlockKindOf(
        UsingDirectiveSyntax usingDirective)
    {
        if (usingDirective
            .GlobalKeyword
            .IsKind(
                SyntaxKind.GlobalKeyword))
        {
            return 0;
        }

        if (usingDirective
            .StaticKeyword
            .IsKind(
                SyntaxKind.StaticKeyword))
        {
            return 2;
        }

        if (usingDirective
                .Alias is not null)
        {
            return 3;
        }

        return 1;
    }

    public override SyntaxNode? VisitCompilationUnit(
        CompilationUnitSyntax node)
        => base
            .VisitCompilationUnit(
                node
                    .WithUsings(
                        SortUsings(
                            node
                                .Usings)));

    public override SyntaxNode? VisitFileScopedNamespaceDeclaration(
        FileScopedNamespaceDeclarationSyntax node)
        => base
            .VisitFileScopedNamespaceDeclaration(
                node
                    .WithUsings(
                        SortUsings(
                            node
                                .Usings)));

    public override SyntaxNode? VisitNamespaceDeclaration(
        NamespaceDeclarationSyntax node)
        => base
            .VisitNamespaceDeclaration(
                node
                    .WithUsings(
                        SortUsings(
                            node
                                .Usings)));

    private SyntaxList<UsingDirectiveSyntax> SortUsings(
        SyntaxList<UsingDirectiveSyntax> usings)
    {
        if (usings.Count < 2)
        {
            return usings;
        }

        if (BlockCarriesConditionalDirective(
            usings))
        {
            return usings;
        }

        var sorted
            = usings
                .GroupBy(
                    BlockKindOf)
                .OrderBy(
                    group => group
                        .Key)
                .SelectMany(
                    SortBlock)
                .ToArray();

        // The first directive owns the run's leading trivia (file header, blank lines);
        // it must travel to whichever directive now sorts first.
        if (!ReferenceEquals(
            sorted[0],
            usings[0]))
        {
            var oldFirstIndex
                = Array
                    .IndexOf(
                        sorted,
                        usings[0]);

            var syntaxTriviaList
                = usings[0]
                    .GetLeadingTrivia();

            sorted[oldFirstIndex]
                = usings[0]
                    .WithLeadingTrivia(
                        sorted[0]
                            .GetLeadingTrivia());

            sorted[0]
                = sorted[0]
                    .WithLeadingTrivia(
                        syntaxTriviaList);
        }

        return SyntaxFactory
            .List(
                sorted);
    }

    // Conditional directives ride along as trivia on the using nodes, so sorting would
    // re-pair them and move whatever follows into the wrong branch.
    private static bool BlockCarriesConditionalDirective(
        SyntaxList<UsingDirectiveSyntax> usings)
        => usings
            .Any(
                usingDirective => usingDirective
                    .ContainsDirectives
                    && usingDirective
                        .GetLeadingTrivia()
                        .Concat(
                            usingDirective
                                .GetTrailingTrivia())
                        .Any(
                            ConditionalDirectives.IsConditionalDirective));

    private IEnumerable<UsingDirectiveSyntax> SortBlock(
        IGrouping<int, UsingDirectiveSyntax> block)
    {
        // System sorts first only in the global and plain blocks; the static and alias
        // blocks stay purely alphabetical.
        var hoistSystem
            = sortSystemDirectivesFirst
                && block
                    .Key is 0
                        or 1;

        return block
            .OrderByDescending(
                usingDirective => hoistSystem
                    && IsSystemNamespace(
                        usingDirective))
            .ThenBy(
                SortKeyOf,
                StringComparer.Ordinal);
    }

    private static bool IsSystemNamespace(
        UsingDirectiveSyntax usingDirective)
    {
        var name
            = usingDirective
                .Name
                ?.ToString()
                ?? string.Empty;

        return name == "System"
            || name
                .StartsWith(
                    "System.",
                    StringComparison.Ordinal);
    }

    // A name wrapped across lines carries its wrap trivia in the node text, and a newline
    // sorts before every letter; stripping whitespace keeps the order idempotent once the
    // formatter unwraps it.
    private static string SortKeyOf(
        UsingDirectiveSyntax usingDirective)
    {
        var name
            = usingDirective
                .Alias
                ?.Name
                .ToString()
                ?? usingDirective
                    .Name
                    ?.ToString()
                ?? string.Empty;

        return string
            .Concat(
                name
                    .Where(
                        character => !char
                            .IsWhiteSpace(
                                character)));
    }
}
