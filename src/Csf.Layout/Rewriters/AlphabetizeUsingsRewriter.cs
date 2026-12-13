using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Layout.Rewriters;

/// <summary>
/// Alphabetises using directives within each using block (global / regular /
/// static / alias), optionally hoisting System.* first within each block.
/// Spec § 4.6. Directives are never moved between blocks — block separation is
/// the renderer's job.
/// </summary>
public sealed class AlphabetizeUsingsRewriter(
    bool sortSystemDirectivesFirst = true)
    : CSharpSyntaxRewriter
{
    // Internal so UsingsVisitor can reuse the same kind classification when grouping directives
    // for dotnet_separate_import_directive_groups (kind is part of the group key).
    internal static int BlockKindOf(
        UsingDirectiveSyntax usingDirective)
    {
        if (usingDirective.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
        {
            return 0;
        }

        if (usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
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
                            node.Usings)));

    public override SyntaxNode? VisitFileScopedNamespaceDeclaration(
        FileScopedNamespaceDeclarationSyntax node)
        => base
            .VisitFileScopedNamespaceDeclaration(
                node
                    .WithUsings(
                        SortUsings(
                            node.Usings)));

    public override SyntaxNode? VisitNamespaceDeclaration(
        NamespaceDeclarationSyntax node)
        => base
            .VisitNamespaceDeclaration(
                node
                    .WithUsings(
                        SortUsings(
                            node.Usings)));

    private SyntaxList<UsingDirectiveSyntax> SortUsings(
        SyntaxList<UsingDirectiveSyntax> usings)
    {
        if (usings.Count < 2)
        {
            return usings;
        }

        if (BlockCarriesConditionalDirective(usings))
        {
            return usings;
        }

        var sorted
            = usings
                .GroupBy(
                    BlockKindOf)
                .OrderBy(group => group.Key)
                .SelectMany(
                    SortBlock)
                .ToArray();

        // The first directive owns the block's leading trivia (file-header
        // comment, blank lines). Swap that trivia onto whatever now sorts first
        // so it is neither lost nor duplicated onto two directives.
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
                        sorted[0].GetLeadingTrivia());

            sorted[0]
                = sorted[0]
                    .WithLeadingTrivia(
                        syntaxTriviaList);
        }

        return SyntaxFactory
            .List(
                sorted);
    }

    // Reordering usings that are interleaved with #if/#elif/#else/#endif is
    // unsafe: the conditional directives ride along as leading/trailing trivia
    // on the using nodes, so sorting re-pairs them — silently moving whatever
    // follows (a namespace, a class) into the wrong branch. #246: it buried
    // ExpressionValueProvider in a dead !HAVE_LINQ branch on netstandard2.0,
    // yielding CS0246. Alphabetising is cosmetic; correctness wins, so a block
    // carrying any conditional directive is left exactly as written.
    private static bool BlockCarriesConditionalDirective(
        SyntaxList<UsingDirectiveSyntax> usings)
        => usings
            .Any(
                usingDirective =>
                    usingDirective
                        .ContainsDirectives
                    && usingDirective
                        .GetLeadingTrivia()
                        .Concat(
                            usingDirective.GetTrailingTrivia())
                        .Any(
                            IsConditionalDirective));

    private static bool IsConditionalDirective(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.IfDirectiveTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.ElifDirectiveTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.ElseDirectiveTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.EndIfDirectiveTrivia);

    private IEnumerable<UsingDirectiveSyntax> SortBlock(
        IGrouping<int, UsingDirectiveSyntax> block)
    {
        // System.* sorts first only in the global-using and plain-using blocks
        // when sortSystemDirectivesFirst is enabled; the static and alias blocks
        // are always pure alphabetical (spec § 4.6).
        var hoistSystem
            = sortSystemDirectivesFirst
                && block
                    .Key is 0
                        or 1;

        return block
            .OrderByDescending(
                usingDirective =>
                    hoistSystem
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

    // Aliases sort by the alias identifier; every other directive by its
    // namespace/type. A directive's name can be wrapped across lines in the
    // source, so its node text carries the wrap trivia — a newline (which sorts
    // before every letter) plus indentation. All whitespace is stripped so the
    // key is the name alone; otherwise a wrapped using sorts to the front, and
    // once the formatter un-wraps it the next pass sorts differently (the sort
    // would not be idempotent).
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
                        character =>
                            !char
                                .IsWhiteSpace(
                                    character)));
    }
}
