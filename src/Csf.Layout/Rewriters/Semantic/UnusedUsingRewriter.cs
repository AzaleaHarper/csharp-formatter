using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a top-level <c>using</c> directive the COMPILER itself proves unnecessary —
/// <c>using System.Text;</c> in a file that names nothing from <c>System.Text</c> is
/// deleted. The decision is NOT a hand-rolled symbol→namespace map (which gets extension
/// methods, attributes, and query syntax wrong); it reads the compiler's own
/// <c>CS8019</c> "Unnecessary using directive" diagnostic off the
/// <see cref="SemanticModel"/>, which is authoritative and extension-method-aware. A
/// using flagged <c>CS8019</c> contributes no symbol the file actually binds against, so
/// removing it cannot change meaning.
/// </summary>
/// <remarks>
/// <para>
/// WHY CS8019 RATHER THAN A NAMESPACE MAP. The hard cases for "is this using used?" are
/// the ones a naive walk misses: an extension method (<c>xs.Where(..)</c> needs
/// <c>System.Linq</c> even though <c>Where</c> never appears as a qualified name), an
/// attribute, a name surfaced only through LINQ query syntax. The C# binder already
/// resolves every one of these and reports the leftover usings as <c>CS8019</c> (a hidden
/// diagnostic). Trusting that diagnostic means csf is exactly as correct as the compiler.
/// </para>
/// <para>
/// SAFETY GUARD 1 — the positive-proof floor. csf builds a BEST-EFFORT, per-file
/// compilation; it is not guaranteed complete. A using can look unnecessary merely
/// because the symbol that needed it failed to bind (a missing project reference, a type
/// defined in a sibling file the per-file model does not see). So <c>CS8019</c> is trusted
/// ONLY when the file binds with ZERO errors: if <see cref="HasErrors"/> reports any
/// error-severity diagnostic — an unresolved type / name, or (the case that motivated
/// this) a <c>CS0122</c> "inaccessible" when csf's per-project compilation does not honour
/// an <c>InternalsVisibleTo</c> grant — every using in the file is KEPT. This is positive
/// proof only: a fully clean bind is required before a removal, never inferred from
/// absence of a use.
/// </para>
/// <para>
/// SAFETY GUARD 2 — the disabled-text (<c>#if</c>) blind spot. csf parses ONE preprocessor
/// configuration, so a reference living only inside an inactive <c>#if</c> branch is
/// <see cref="SyntaxKind.DisabledTextTrivia"/> — invisible to both the binder and
/// <c>CS8019</c>. Removing a using needed by that hidden branch would break the build under
/// the symbols that activate it. An earlier guard kept a using only when an identifier of
/// its NAMESPACE NAME (<c>System</c>, <c>Text</c> for <c>using System.Text;</c>) appeared in
/// disabled text — but a using earns its keep through the TYPES it imports
/// (<c>StringBuilder</c>, <c>SerializationInfo</c>), whose names differ from the namespace,
/// so namespace-name matching missed the type reference and dropped a needed using
/// (Newtonsoft.Json, multi-TFM, broke this way). csf never compiles the disabled branch, so
/// it cannot resolve WHICH using a hidden type needs. The guard is therefore conservative at
/// the FILE level: if any disabled branch carries ANY identifier
/// (<see cref="DisabledTextGuard.ContainsAnyIdentifier"/>), KEEP every <c>CS8019</c> using in
/// the file. Removals proceed only when the disabled text holds no identifier (empty /
/// comment-only / punctuation-only) or there is no disabled text at all — the common case,
/// where full cleanup is preserved. The false positive is a missed removal, never a break.
/// </para>
/// <para>
/// V1 SCOPE. Only compilation-unit-level usings are considered: <see cref="VisitCompilationUnit"/>
/// is the sole override, so a using nested in a namespace body
/// (<see cref="NamespaceDeclarationSyntax"/> / <see cref="FileScopedNamespaceDeclarationSyntax"/>)
/// is left untouched. <see cref="ShouldRemove"/> additionally KEEPS a <c>global using</c>
/// (it serves the whole compilation, not this file), a <c>using static</c>, a using alias
/// (<c>using X = …</c>), any using whose span contains preprocessor directives, and any
/// using carrying a comment in its trivia — the file-header / copyright comment the parser
/// attaches to the first using, or a trailing note — since removing the directive would
/// drop the comment with it (see <see cref="DirectiveTriviaHasComment"/>). Each kept case
/// would need its own removal proof (or comment relocation) this version deliberately does
/// not attempt.
/// </para>
/// <para>
/// As with the sibling semantic rewriters, the model is queried on the ORIGINAL
/// <c>node</c> (the model is bound to the pre-pass tree; the visited copy is detached) and
/// the SURVIVING directives are taken from the VISITED copy so any inner rewrite is kept.
/// A <see cref="UsingDirectiveSyntax"/> has nothing inner for a sibling pass to rewrite,
/// so <c>node.Usings[i]</c> and <c>visited.Usings[i]</c> correspond 1:1 and the original
/// span is a valid key into the VISITED list.
/// </para>
/// </remarks>
public sealed class UnusedUsingRewriter
    : CSharpSyntaxRewriter
{
    private readonly SemanticModel _model;

    public UnusedUsingRewriter(
        SemanticModel model)
    {
        ArgumentNullException.ThrowIfNull(
            model);

        _model
            = model;
    }

    // True when any trivia anywhere in the directive's full span (the `using` keyword's
    // leading trivia through the semicolon's trailing trivia) is a comment. DescendantTrivia
    // spans exactly the directive's own tokens' trivia, so it catches the header comment, a
    // mid-directive `/* */`, and a trailing line comment alike.
    private static bool DirectiveTriviaHasComment(
        UsingDirectiveSyntax usingDirective)
        => usingDirective
            .DescendantTrivia()
            .Any(
                IsComment);

    // GUARD 1 (positive-proof floor): trust CS8019 ONLY when csf's best-effort, per-file
    // compilation reports NO error of any kind for the file. Enumerating specific ids was a
    // trap — an `internal` type used cross-assembly via InternalsVisibleTo surfaces as
    // CS0122 "inaccessible" when csf's per-project compilation does not honour the IVT grant,
    // which a fixed list (CS0103/CS0234/CS0246/CS1061) missed, so the rule dropped a needed
    // using. ANY error means csf's view of the file diverges from the real build, so its
    // CS8019 verdict cannot be trusted: veto ALL removals in the file. (CS8019 itself is a
    // Hidden diagnostic, so it never trips this gate.)
    private bool HasErrors()
        => _model
            .GetDiagnostics()
            .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

    private static bool IsComment(
        SyntaxTrivia trivia)
        => trivia
            .IsKind(
                SyntaxKind.SingleLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia
                .IsKind(
                    SyntaxKind.MultiLineDocumentationCommentTrivia);

    private static bool ShouldRemove(
        HashSet<TextSpan> unusedSpans,
        UsingDirectiveSyntax usingDirective)
    {
        // The compiler did not flag this directive: it contributes a bound symbol, keep it.
        if (!unusedSpans
            .Contains(
                usingDirective
                    .Span))
        {
            return false;
        }

        // A `global using` serves the whole compilation, not just this file — CS8019 on it
        // reflects only this file's needs, so removing it could break others. KEEP (v1).
        if (usingDirective.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
        {
            return false;
        }

        // `using static T;` and `using X = …;` each need their own removal proof; v1 KEEPS.
        if (usingDirective.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
        {
            return false;
        }

        if (usingDirective
                .Alias is not null)
        {
            return false;
        }

        // A directive whose span contains preprocessor trivia straddles a configuration we
        // cannot reason about wholesale — KEEP rather than risk unbalancing directives.
        if (usingDirective.ContainsDirectives)
        {
            return false;
        }

        // A comment in the directive's trivia — most commonly a file-header / copyright
        // comment that the parser attaches as the FIRST using's leading trivia, but also a
        // trailing `// note` — would be silently dropped along with the directive. Mirroring
        // RedundantElseRewriter's no-comment-loss veto, KEEP any commented using; v1 does not
        // attempt to relocate the comment onto a surviving node.
        if (DirectiveTriviaHasComment(usingDirective))
        {
            return false;
        }

        // GUARD 2 (the disabled-`#if` blind spot) is now a file-level veto applied in
        // VisitCompilationUnit, not a per-using test here: a CS8019 using survives the
        // per-using vetoes above, then the whole file is kept if any disabled branch carries
        // an identifier (see the remarks).
        return true;
    }

    // The source spans the compiler flagged CS8019 ("Unnecessary using directive") on, in
    // the ORIGINAL tree. A directive whose span is in this set carries no symbol the file
    // binds against. Hashed for O(1) membership against each directive's span.
    private HashSet<TextSpan> UnnecessaryUsingSpans()
        => _model
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Id == "CS8019")
            .Select(
                diagnostic =>
                    diagnostic
                        .Location
                        .SourceSpan)
            .ToHashSet();

    public override SyntaxNode? VisitCompilationUnit(
        CompilationUnitSyntax node)
    {
        var compilationUnitSyntax
            = (CompilationUnitSyntax)base
                .VisitCompilationUnit(
                    node)!;

        // GUARD 1: trust CS8019 only when the file otherwise binds (see remarks).
        if (HasErrors())
        {
            return compilationUnitSyntax;
        }

        var unusedSpans
            = UnnecessaryUsingSpans();

        if (unusedSpans.Count == 0)
        {
            return compilationUnitSyntax;
        }

        // GUARD 2 (the disabled-`#if` blind spot, file-level): any identifier in a disabled
        // branch could be the TYPE a using imports — whose name need not match the namespace
        // csf can match against — so csf cannot tell which using that hidden reference needs.
        // Conservatively KEEP every using in the file (see remarks).
        if (DisabledTextGuard.ForNode(node).ContainsAnyIdentifier())
        {
            return compilationUnitSyntax;
        }

        // Decide on the ORIGINAL directive (the model's tree), keep the VISITED directive.
        var survivors
            = compilationUnitSyntax
                .Usings
                .Where((_, index) => !ShouldRemove(unusedSpans, node.Usings[index]))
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
}
