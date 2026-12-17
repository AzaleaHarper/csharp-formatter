using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a top-level <c>using</c> directive the compiler reports as unnecessary
/// (<c>CS8019</c>) under every framework the file is compiled for (spec § 12).
/// </summary>
/// <remarks>
/// <para>
/// The compiler's own diagnostic is used rather than a symbol-to-namespace map because the
/// binder already resolves the cases a walk misses: extension methods, attributes, names
/// surfaced only through query syntax.
/// </para>
/// <para>
/// csf's compilation is best-effort, so a using can look unnecessary merely because the
/// symbol that needed it failed to bind (a missing reference, an <c>InternalsVisibleTo</c>
/// grant csf does not honour, which surfaces as <c>CS0122</c>). <c>CS8019</c> is therefore
/// trusted only when no model reports an error, and only when every per-framework model
/// agrees: a using needed inside one framework's <c>#if</c> branch is not <c>CS8019</c> in
/// that framework's model, so the per-model span sets are intersected.
/// </para>
/// <para>
/// A reference inside an inactive <c>#if</c> branch is disabled text, invisible to the binder
/// in every configuration csf has a model for. A using earns its keep through the types it
/// imports, whose names differ from the namespace, so csf cannot tell which using a hidden
/// identifier needs; when any disabled branch carries any identifier, every using in the file
/// is kept.
/// </para>
/// <para>
/// A <c>global using</c> serves the whole compilation, so this file's <c>CS8019</c> says
/// nothing about it; a <c>using static</c>, an alias and a directive containing preprocessor
/// trivia each need a proof of their own; and a directive carrying a comment (the file header
/// the parser attaches to the first using, a trailing note) would take the comment with it.
/// All are kept.
/// </para>
/// <para>
/// The models are bound to the pre-pass tree, so decisions are made on the original
/// <c>node</c> and the survivors taken from the visited copy; a using directive has nothing
/// inner for a sibling pass to rewrite, so the two lists correspond index for index.
/// </para>
/// </remarks>
public sealed class UnusedUsingRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    // Element 0 is the primary bound model; the rest are the file's models in the project's
    // other framework compilations.
    private readonly IReadOnlyList<SemanticModel> _models;

    public UnusedUsingRewriter(
        SemanticModel model)
        : this(
            [
                model
            ]) { }

    /// <param name="models">
    /// Element 0 is the primary bound model; the remaining elements are this file's model in the
    /// project's other framework compilations.
    /// </param>
    public UnusedUsingRewriter(
        IReadOnlyList<SemanticModel> models)
    {
        ArgumentNullException
            .ThrowIfNull(
                models);

        if (models.Count == 0)
        {
            throw new ArgumentException(
                """At least one semantic model is required (element 0 is the primary bound model).""",
                nameof(models));
        }

        _models
            = models;

        _model
            = models[0];
    }

    public override SyntaxNode? VisitCompilationUnit(
        CompilationUnitSyntax node)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)base
                .VisitCompilationUnit(
                    node)!;

        // The syntactic vetoes run first so that a file they decide skips the diagnostic
        // bind, the rule's dominant cost.
        if (node.Usings.Count == 0)
        {
            return compilationUnitSyntax;
        }

        if (!node
            .Usings
            .Any(
                IsRemovalCandidate))
        {
            return compilationUnitSyntax;
        }

        // ContainsDirectives is O(1) and spares the common directive-free file the guard's
        // full-trivia walk.
        if (node
            .ContainsDirectives
            && DisabledTextGuard
                .ForNode(
                    node)
                .ContainsAnyIdentifier())
        {
            return compilationUnitSyntax;
        }

        if (!TryUnnecessaryUsingSpans(
            node,
            out var unusedSpans))
        {
            return compilationUnitSyntax;
        }

        if (unusedSpans.Count == 0)
        {
            return compilationUnitSyntax;
        }

        var survivors
            = compilationUnitSyntax
                .Usings
                .Where(
                    (_, index) => !ShouldRemove(
                        unusedSpans,
                        node
                            .Usings[index]))
                .ToArray();

        if (survivors.Length == compilationUnitSyntax.Usings.Count)
        {
            return compilationUnitSyntax;
        }

        return compilationUnitSyntax
            .WithUsings(
                List(
                    survivors));
    }

    // One GetDiagnostics call per model serves both the error veto and the CS8019 spans; it is
    // the rule's dominant cost. Each model is rebound onto the current tree first so that the
    // spans key into node.Usings[i].Span (only element 0 is rebound by the pipeline), and under
    // a nullable-disabled derivative so the bind skips nullable flow analysis
    // (SemanticModelRebind explains why the verdict is unchanged).
    private bool TryUnnecessaryUsingSpans(
        CompilationUnitSyntax node,
        out HashSet<TextSpan> unusedSpans)
    {
        unusedSpans
            = new();

        var first
            = true;

        foreach (var model in _models)
        {
            var diagnostics
                = SemanticModelRebind
                    .OntoNodeTreeWithNullableDisabled(
                        model,
                        node)
                    .GetDiagnostics();

            if (diagnostics
                .Any(
                    diagnostic => diagnostic
                        .Severity
                        == DiagnosticSeverity.Error))
            {
                return false;
            }

            var cs8019Spans
                = diagnostics
                    .Where(
                        diagnostic => diagnostic.Id == "CS8019")
                    .Select(
                        diagnostic => diagnostic
                            .Location
                            .SourceSpan)
                    .ToHashSet();

            if (first)
            {
                unusedSpans
                    = cs8019Spans;

                first
                    = false;

                continue;
            }

            unusedSpans
                .IntersectWith(
                    cs8019Spans);
        }

        return true;
    }

    private static bool ShouldRemove(
        HashSet<TextSpan> unusedSpans,
        UsingDirectiveSyntax usingDirective)
    {
        if (!unusedSpans
            .Contains(
                usingDirective
                    .Span))
        {
            return false;
        }

        return IsRemovalCandidate(
            usingDirective);
    }

    // The syntactic vetoes; the class remarks give the reason for each.
    private static bool IsRemovalCandidate(
        UsingDirectiveSyntax usingDirective)
    {
        if (usingDirective
            .GlobalKeyword
            .IsKind(
                SyntaxKind.GlobalKeyword))
        {
            return false;
        }

        if (usingDirective
            .StaticKeyword
            .IsKind(
                SyntaxKind.StaticKeyword))
        {
            return false;
        }

        if (usingDirective
                .Alias is not null)
        {
            return false;
        }

        if (usingDirective
            .ContainsDirectives)
        {
            return false;
        }

        if (DirectiveTriviaHasComment(
            usingDirective))
        {
            return false;
        }

        return true;
    }

    private static bool DirectiveTriviaHasComment(
        UsingDirectiveSyntax usingDirective)
        => usingDirective
            .DescendantTrivia()
            .Any(
                CommentTrivia.IsAny);
}
