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
/// ONLY when the file binds with ZERO errors: if <see cref="TryUnnecessaryUsingSpans"/> sees any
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
/// MULTI-TFM SAFETY (spec § 6), FOLD-ONLY — NO host-fallback gate. A multi-targeting project
/// compiles the file under every TFM, and a using used only under one TFM's <c>#if</c> branch
/// (<c>using System.Text.Json;</c> needed only inside <c>#if NET9_0</c>) is genuinely unused
/// under the others. csf parses ONE preprocessor configuration, so this previously rode on the
/// coarse <see cref="DisabledTextGuard"/> text approximation; with a real per-TFM model for each
/// configuration the using is now SEEN as used by the TFM whose <c>#if</c> activates it. The
/// rewriter therefore folds over EVERY one of the file's per-TFM models
/// (<see cref="_models"/>, element 0 the primary bound model): a using is removed only when it is
/// <c>CS8019</c> in <em>every</em> model AND no model reports an error — both decided in one
/// diagnostic bind per model by <see cref="TryUnnecessaryUsingSpans"/> — i.e. the per-model
/// unnecessary-using span sets are INTERSECTED (a using ANY model
/// binds against, or that ANY model could not soundly judge because it has errors, is KEPT).
/// Unlike the nullable-sensitive rules, there is NO <c>referencesAreApproximate</c> gate: a using
/// unused under net11's SUPERSET of APIs is necessarily unused under an older TFM's subset, and the
/// host-fallback floor errs toward "used" (its approximate references resolve MORE, not fewer,
/// names) — which only ever KEEPS a using, so the fold is already host-fallback-safe. An earlier
/// semantic pass may re-parent the file into a new tree, and only element 0 is rebound by the
/// pipeline, so each model is rebound onto the CURRENT tree — under a NULLABLE-DISABLED
/// derivative of its compilation, so the bind skips nullable flow analysis without changing the
/// CS8019 / error verdict (see <see cref="SemanticModelRebind.OntoNodeTreeWithNullableDisabled"/>)
/// — before its diagnostics are pulled, guaranteeing each directive's <see cref="TextSpan"/> is
/// comparable across models and keys into <c>node.Usings[i].Span</c>. The
/// <see cref="DisabledTextGuard"/> veto is KEPT as belt-and-suspenders. A single-TFM project /
/// single-file mode passes a 1-element list → byte-identical to the prior behaviour.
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

    // Element 0 is the primary (bound) model — the same model every single-model path uses; the
    // remaining elements are the file's model in the project's OTHER TFM compilations (multi-TFM
    // safety, spec § 6). A using is removable only if it is CS8019 under EVERY model and the file
    // binds error-free under EVERY model; a single-TFM project (or the no-workspace / BCL-fallback
    // path) has exactly one element, so the fold is byte-identical to today.
    private readonly IReadOnlyList<SemanticModel> _models;

    /// <summary>
    /// Single-model construction — the file is compiled under exactly one TFM (or csf runs in
    /// single-file / BCL-fallback mode). Equivalent to the multi-model ctor with a 1-element list.
    /// </summary>
    public UnusedUsingRewriter(
        SemanticModel model)
        : this(
            [
                model
            ]) { }

    /// <summary>
    /// Multi-TFM construction (spec § 6): <paramref name="models"/> element 0 is the primary bound
    /// model; the remaining elements are this file's model in the project's other TFM compilations.
    /// A using is removed only when it is <c>CS8019</c> "unnecessary" under <em>every</em> model and
    /// the file binds error-free under <em>every</em> model — so a using needed only inside one TFM's
    /// <c>#if</c> branch is SEEN as used by that TFM and KEPT. There is no host-fallback gate: a
    /// using unused under net11's API superset is unused under an older TFM's subset, and the
    /// approximate-references floor only ever resolves MORE names (keeping a using), so the fold is
    /// host-fallback-safe by construction. A 1-element list (single-TFM project / single-file mode)
    /// is byte-identical to the prior single-model behaviour.
    /// </summary>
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

        // PRE-BIND GATES, cheapest first. Every early return below leaves the file
        // byte-identical to the post-bind path (each corresponds to a provably-empty
        // removal set or an unconditional veto); their point is to skip the diagnostic
        // bind — the rule's dominant cost, a full-tree body bind per model — whenever
        // its verdict cannot matter.
        //
        // Gate A: no top-level using at all (v1 scope never touches namespace-nested
        // usings) — nothing this rule could ever remove.
        if (node.Usings.Count == 0)
        {
            return compilationUnitSyntax;
        }

        // Gate B: every directive fails the cheap per-using vetoes (global / static /
        // alias / directive-spanning / commented) — the removal set is empty whatever
        // CS8019 says, so the bind would be pure waste.
        if (!node
            .Usings
            .Any(
                IsRemovalCandidate))
        {
            return compilationUnitSyntax;
        }

        // Gate C = GUARD 2 (the disabled-`#if` blind spot, file-level): any identifier in
        // a disabled branch could be the TYPE a using imports — whose name need not match
        // the namespace csf can match against — so csf cannot tell which using that hidden
        // reference needs. Conservatively KEEP every using in the file (see remarks). The
        // veto is purely syntactic, so it runs BEFORE the bind — an `#if`-carrying file
        // skips the bind entirely. The O(1) ContainsDirectives check keeps the common
        // directive-free file from paying the guard's full-trivia walk.
        if (node
                .ContainsDirectives
            && DisabledTextGuard
                .ForNode(
                    node)
                .ContainsAnyIdentifier())
        {
            return compilationUnitSyntax;
        }

        // GUARD 1 + the CS8019 "unnecessary using" spans together, from ONE diagnostic bind per
        // model (GetDiagnostics is the rule's dominant cost). False ⇒ a model reported an error, so
        // csf's view diverges from the real build and its CS8019 verdict is untrustworthy — veto
        // every removal (see remarks). The diagnostics are pulled on the ORIGINAL `node` tree (each
        // model rebound onto it) — the same tree ShouldRemove keys the CS8019 spans against below.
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

        // Decide on the ORIGINAL directive (the model's tree), keep the VISITED directive.
        var survivors
            = compilationUnitSyntax
                .Usings
                .Where(
                    (_, index) =>
                        !ShouldRemove(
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

    // Binds each TFM model's diagnostics for the file ONCE and derives BOTH guards from that single
    // list — GetDiagnostics is the rule's dominant cost, so it must not run twice (once for errors,
    // once for CS8019). Returns FALSE on GUARD 1: any model reporting an ERROR means csf's
    // best-effort per-file compilation diverges from the real build (an `internal` type used via
    // InternalsVisibleTo surfaces as CS0122 when csf's compilation does not honour the IVT grant,
    // which a fixed id list missed), so its CS8019 verdict cannot be trusted — veto every removal.
    // (CS8019 is Hidden, so it never trips GUARD 1.) Otherwise returns TRUE with the spans flagged
    // CS8019 ("Unnecessary using directive") under EVERY model — the INTERSECTION of each model's
    // unnecessary set (spec § 6 multi-TFM fold): a using needed only inside one TFM's `#if` branch
    // is NOT CS8019 in that TFM's model, so it drops out and is KEPT. For a 1-element list this is
    // exactly the prior single-model set, so removal stays byte-identical.
    //
    // ROBUSTNESS (spec § 6, mirrors the cast fix). Removal keys CS8019 spans against the CURRENT
    // tree's `node.Usings[i].Span`, but an extra TFM model's diagnostics are spans in its STALE
    // parse-time tree (only element 0 is rebound by the pipeline). Usings sit at the file top and
    // body rewrites do not move them, so the spans happen to coincide today — but to GUARANTEE the
    // spans are comparable, each model is rebound onto the current `node` tree before its
    // diagnostics are pulled. See SemanticModelRebind.
    //
    // PERF — the bind runs under a NULLABLE-DISABLED derivative of each model's compilation
    // (OntoNodeTreeWithNullableDisabled), so GetDiagnostics skips Roslyn's nullable flow analysis
    // of every method body — the dominant cost of this rule's full-tree bind. The verdict is
    // byte-identical: CS8019's using-usage computation is symbolic (nullable context never changes
    // which usings bind), and nullable context moves only WARNINGS (CS86xx under enable, CS8632
    // under disable) — never error-severity diagnostics — so the error veto sees the same error
    // set; see the helper's remarks for the full argument.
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
                    diagnostic =>
                        diagnostic.Severity == DiagnosticSeverity.Error))
            {
                return false;
            }

            var cs8019Spans
                = diagnostics
                    .Where(diagnostic => diagnostic.Id == "CS8019")
                    .Select(
                        diagnostic =>
                            diagnostic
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
        // The compiler did not flag this directive: it contributes a bound symbol, keep it.
        if (!unusedSpans
            .Contains(
                usingDirective.Span))
        {
            return false;
        }

        // GUARD 2 (the disabled-`#if` blind spot) is a file-level veto applied in
        // VisitCompilationUnit, not a per-using test here: a CS8019 using survives the
        // per-using vetoes in IsRemovalCandidate, then the whole file is kept if any
        // disabled branch carries an identifier (see the remarks).
        return IsRemovalCandidate(
            usingDirective);
    }

    // The cheap, purely syntactic per-using vetoes — every test a directive must pass
    // before its CS8019 verdict even matters. Shared by ShouldRemove and by
    // VisitCompilationUnit's pre-bind gate: a file where NO directive passes these can
    // skip the diagnostic bind entirely, because the removal set is empty whatever the
    // compiler would say.
    private static bool IsRemovalCandidate(
        UsingDirectiveSyntax usingDirective)
    {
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

        return true;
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
}
