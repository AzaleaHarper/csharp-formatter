using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Removes a <c>private</c> field the COMPILER itself proves unused across the whole
/// project compilation. Two compiler diagnostics drive it, both computed over the ENTIRE
/// compilation — hand-written siblings AND the SDK-pre-emitted generated trees folded in by
/// #150 — so a private field used only by a generated partial (MVVM
/// <c>[ObservableProperty]</c>, <c>[GeneratedRegex]</c>, …) is seen as used and KEPT. This
/// is csf's first <see cref="RuleScope.CrossFile"/> rule.
/// <list type="bullet">
/// <item><c>CS0169</c> ("the field is never used") — a pure declaration delete (no read, no
/// write, so no assignment to clean up).</item>
/// <item><c>CS0414</c> ("assigned but its value is never used") — the field is written but
/// never read, so removal must delete the declaration AND every assignment. Slice 2 removes
/// such a field only in the SAFE SUBSET where both removal hazards are avoided: every
/// assignment lives in the declaring file (<see cref="UnusedMemberSafety.AllAssignmentsInDeclaringFile"/>
/// — a write in a sibling/generated partial is unrewritable) AND every assignment's RHS is
/// provably side-effect-free (<see cref="UnusedMemberSafety.IsSideEffectFree"/> — dropping
/// the write must not drop an observable effect). When removable, the declarator and each
/// in-file assignment STATEMENT are deleted together.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// THE MOST DANGEROUS RULE IN THE SYSTEM. csf's per-project compilation is BEST-EFFORT,
/// not guaranteed complete, and a removal acting on ABSENCE of usage deletes live code the
/// moment a usage is unseen (unloaded project, unresolved reference, reflection, inactive
/// <c>#if</c>). Every gate in the safety floor exists to convert "looks unused" into
/// POSITIVE proof of non-usage on a complete picture, and to bail otherwise:
/// </para>
/// <list type="number">
/// <item>Workspace fully sound — the <c>workspaceFullySound</c> ctor flag (threaded from
/// <c>Csf.Cli.FormatRunner</c>, which reads
/// <c>Csf.Workspace.SemanticModelProvider.CurrentWorkspaceIsFullySound</c>; Csf.Layout does
/// not depend on Csf.Workspace, so the soundness fact arrives the same way the
/// language-version gate flags do). A Degraded/Failed workspace — and single-file mode,
/// where the flag defaults <c>false</c> — skips removal entirely (an unloaded project could
/// reference the field).</item>
/// <item>File binds clean — the <c>HasErrors</c> floor, exactly as
/// <see cref="UnusedUsingRewriter"/>: any error-severity diagnostic means csf's view of the
/// file diverges from the real build, so its <c>CS0169</c>/<c>CS0414</c> verdict cannot be
/// trusted.</item>
/// <item>Positive non-usage — the compiler's own <c>CS0169</c>/<c>CS0414</c>, never a
/// hand-rolled "I didn't find a use".</item>
/// <item>Conservative attribute guard — keep a field bearing any known
/// reflection/serialization/DI/test attribute, any UNKNOWN/custom attribute, or whose
/// containing type carries a type-level serialization marker.</item>
/// <item>Disabled-<c>#if</c> guard — a member whose name appears as a whole word in the
/// inactive <c>#if</c> text of any file of the compilation
/// (<see cref="CompilationUsageIndex.IsNamedInDisabledText"/>) is kept, a method with everything
/// it calls.</item>
/// <item>Named-by-a-string guard — a member whose name equals the value of a string literal
/// anywhere in the compilation, or in any compilation of the run when the workspace provides
/// their strings (<see cref="CompilationUsageIndex.IsNamedByAString"/>), may be
/// reached by reflection (<c>GetMethod("Secret")</c>, <c>[UnsafeAccessor(Name = "Secret")]</c>,
/// <c>[MemberData("Cases")]</c>) and is kept, a method with everything it reaches.</item>
/// <item>Structural exclusions — only a <c>private</c> field declarator is removed.</item>
/// </list>
/// <para>
/// Unlike the sibling semantic rewriters that visit-then-keep, this pass DECIDES on the
/// ORIGINAL node: the model is bound to the pre-pass tree, so its diagnostic spans only line
/// up with the original declarators, and a field has nothing inner for a later pass to
/// rewrite (this is the last field-touching pass). Removal is computed UP FRONT in
/// <see cref="RemoveOnePass"/> against the original tree — the dead declarator-name spans and
/// the dead CS0414 assignment-statement spans — then the traversal merely drops nodes whose
/// span is in those sets.
/// </para>
/// <para>
/// FIXED POINT WITHIN ONE RUN (EDGE A). Removing a dead private METHOD can expose a private
/// FIELD as newly-dead — a field read ONLY by that now-removed method becomes
/// <c>CS0169</c>/<c>CS0414</c> after the removal. A single collect-then-remove pass reads
/// field-deadness off the ORIGINAL compilation, where the field is still read, so it would be
/// KEPT and a SECOND csf run would remove it (non-idempotent — <c>--check</c> flags it).
/// <see cref="Visit"/> therefore iterates <see cref="RemoveOnePass"/> to a fixed point: after a
/// pass removes anything it RE-BINDS a fresh model/compilation against the rewritten tree
/// (<see cref="Rebind"/>, exactly as <c>SemanticRewriterPipeline.Rebind</c> does) and a fresh
/// rewriter re-collects dead fields (fresh <c>CS0169</c>/<c>CS0414</c> on the reduced
/// compilation) and dead methods (fresh reachability), repeating until a pass removes nothing.
/// Every iteration uses the same SOUND signals on the progressively-reduced compilation, so
/// soundness is preserved; the iteration count is capped (<see cref="MaxFixpointIterations"/>) as
/// a backstop. The same-file method->field cascade therefore converges in ONE invocation.
/// A CROSS-FILE method->field cascade — the field declared in a DIFFERENT partial file from the
/// dead method — may still take two runs: each <c>Visit</c> rewrites only its own file, so the
/// field's file does not see the method gone until the method's file has been written and the
/// workspace reloaded. That is an accepted, documented v1 edge; same-file convergence is the
/// requirement.
/// </para>
/// <para>
/// MULTI-TFM SAFETY (spec § 6) — CONSERVATIVE GATE, not a per-TFM fold. A multi-targeting
/// project compiles the file under every TFM, and a private member is genuinely removable only
/// when it is dead under EVERY one of those TFM compilations (a member referenced only by code
/// active under one TFM — a helper called inside a sibling's <c>#if NET9_0</c> branch — is LIVE
/// there and must be KEPT). The MEASURED cost of folding the removal decision over every per-TFM
/// model is PROHIBITIVE on a large multi-TFM project: this rule's two whole-compilation signals
/// (<c>Compilation.GetDiagnostics()</c> for the <c>CS0169</c>/<c>CS0414</c> fields, and the
/// <see cref="CompilationUsageIndex"/> reachability walk over EVERY tree for the methods) are paid
/// PER FILE, and <see cref="Csf.Workspace.SemanticModelProvider.AllModelsForTree"/> hands each file
/// a freshly-rebound per-TFM compilation, so folding multiplies that whole-compilation cost by the
/// TFM count on every file (an n-files x n-trees x n-TFMs blow-up the synthetic single-tree
/// micro-benchmark hid but a real Newtonsoft.Json-scale run — ~233 trees x 2 TFMs — surfaced). The
/// other (cheap, per-node) removal rules fold safely; this whole-compilation rule does not. So when
/// the file's project is MULTI-TFM (<see cref="_isProjectMultiTfm"/>, i.e.
/// <see cref="Csf.Workspace.SemanticModelProvider.AllModelsForTree"/> returned more than one model),
/// the rule removes NOTHING and returns the tree untouched. This is a SAFE false-negative (a kept
/// member is a missed cleanup, never a break) and is ≈ today's behaviour: under the shallow parser a
/// multi-TFM file was largely <c>HasErrors</c> -> conservative anyway, so the default-on rule rarely
/// fired on one. The FULL single-TFM removal (the common case) is UNCHANGED. A future
/// FrameworkReferences fidelity pass plus an incremental, cross-file-shared per-TFM index could lift
/// this gate to the correct fold; it is deliberately deferred behind the perf result.
/// </para>
/// <para>
/// Slice scope: <c>CS0169</c> (Slice 1), the <c>CS0414</c> safe subset (Slice 2), private methods
/// (Slice 3), and the multi-TFM conservative gate (Slice 3c). The rule ships ON by default; it can
/// be turned off per file via <c>csf_rule_unused_private_member = false</c> (or
/// <c>dotnet_diagnostic.IDE0051.severity = none</c>), the one code-removal opt-out. It still no-ops
/// outside a fully-sound workspace (single-file mode) AND on any multi-TFM project, so the
/// default-on flip changes nothing for a <c>csf &lt;file.cs&gt;</c> or a multi-targeting library.
/// </para>
/// </remarks>
internal sealed class UnusedPrivateMemberRewriter
    : CSharpSyntaxRewriter
{
    // EDGE-A fixed-point backstop: each productive pass strictly shrinks the member set, so a same-
    // file method->field cascade converges in 2-3 passes. This cap only guards against a
    // hypothetical non-converging loop (it should never fire); reaching it logs a diagnostic and
    // returns the current tree rather than spinning. 16 is comfortably above any real cascade depth.
    private const int MaxFixpointIterations
        = 16;

    // The spans of the ExpressionStatements wrapping a dead CS0414 field's in-file assignments
    // (`_x = 5;`), IN THIS FILE'S TREE. Dropped by VisitExpressionStatement. The field's own
    // initializer is NOT here — it goes with the declarator.
    private HashSet<TextSpan> _deadAssignmentStatementSpans
        = [];

    // The identifier-token spans of the dead private METHODS declared in THIS FILE'S TREE — the
    // ones the whole-compilation reachability (CompilationUsageIndex) proved unreachable from any
    // live anchor AND that clear the per-member floor. Dropped by VisitMethodDeclaration. A whole
    // dead A→B cluster lands here together, so the single traversal removes it in one pass.
    private HashSet<TextSpan> _deadMethodNameSpans
        = [];

    // False when the workspace pre-pass (ProjectDeadCandidateAnalysis) proved this file holds NO
    // removal candidate — Visit then short-circuits BEFORE the whole-compilation reachability /
    // diagnostic work (the rule's O(files²) cost). Defaults true (no pre-pass, single-file, or a
    // non-sound workspace) so the full per-file path runs, byte-identical. A true value never forces
    // a removal — it only DECLINES to skip; every removal decision and safety-floor gate is unchanged.
    // The pre-pass set is a SUPERSET of the files the rule would touch (the per-member floor only ever
    // shrinks removals), so a skipped file provably has nothing removable.
    private readonly bool _hasDeadMemberCandidates;

    // The file's project is MULTI-TFM (its AllModelsForTree returned more than one model). True
    // vetoes ALL removal in the file — the conservative multi-TFM gate (spec § 6): a per-TFM
    // removal fold is correct but its whole-compilation-cost-per-file is prohibitive at scale (see
    // the class remarks), so a multi-TFM file is left untouched (safe false-negative). False for a
    // single-TFM project / single-file mode, where the full removal runs exactly as before.
    private readonly bool _isProjectMultiTfm;

    private readonly bool _isWorkspaceFullySound;

    private readonly SemanticModel _model;

    // Directive trivia rescued from removed members, waiting to be re-attached
    // to the next surviving token (#263). A `#region` in a removed member's
    // leading trivia whose `#endregion` sits on a LATER member must survive the
    // removal, or the pairing breaks (CS1038) and the round-trip guard leaves
    // the whole file permanently unformatted. Always drained within the same
    // pass: a class member is always followed by at least its type's close
    // brace.
    private readonly List<SyntaxTrivia> _pendingRelocatedDirectives
        = [];

    // The string values of every compilation of the run, asked for only when the rule consults the
    // usage index (a walk over every tree); null outside a workspace.
    private readonly Func<IReadOnlySet<string>?>? _stringValuesOfTheRun;

    // The declarator-name spans flagged dead (CS0169 OR a removable CS0414 field) IN THIS
    // FILE'S TREE. Empty until the compilation unit is visited; null-checked nowhere because
    // the empty set simply removes nothing.
    private HashSet<TextSpan> _unusedFieldNameSpans
        = [];

    /// <summary>
    /// Single-model construction — the file is compiled under exactly one TFM (or csf runs in
    /// single-file / BCL-fallback mode). The full removal runs (the common case). Equivalent to the
    /// multi-model ctor with a 1-element list.
    /// </summary>
    public UnusedPrivateMemberRewriter(
        SemanticModel model,
        bool workspaceFullySound)
        : this(
            [
                model
            ],
            workspaceFullySound) { }

    /// <summary>
    /// Multi-TFM construction (spec § 6): <paramref name="models"/> element 0 is the primary bound
    /// model (the one all removal logic uses); the remaining elements, if any, are this file's model
    /// in the project's other TFM compilations. They are NOT folded — a per-TFM removal fold is
    /// correct but its whole-compilation cost per file is prohibitive at scale (see the class
    /// remarks) — they only signal that the project is MULTI-TFM, which VETOES all removal in the
    /// file (a safe false-negative; the FULL single-TFM removal is unchanged). A 1-element list
    /// (single-TFM project / single-file mode) runs the full removal, byte-identical to the prior
    /// single-model behaviour.
    /// </summary>
    public UnusedPrivateMemberRewriter(
        IReadOnlyList<SemanticModel> models,
        bool workspaceFullySound,
        bool fileHasDeadMemberCandidates = true,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun = null)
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

        _model
            = models[0];

        _hasDeadMemberCandidates
            = fileHasDeadMemberCandidates;

        _isProjectMultiTfm
            = models.Count > 1;

        _isWorkspaceFullySound
            = workspaceFullySound;

        _stringValuesOfTheRun
            = stringValuesOfTheRun;
    }

    public override SyntaxNode? Visit(
        SyntaxNode? node)
    {
        if (node is not CompilationUnitSyntax compilationUnit)
        {
            return base
                .Visit(
                    node);
        }

        // SHORT-CIRCUIT (perf). The whole-project pre-pass (ProjectDeadCandidateAnalysis) proved this
        // file holds NO removal candidate, so there is nothing to remove and the expensive
        // whole-compilation reachability/diagnostic work below would only confirm that — skip it. This
        // is what turns the rule's former O(files²) cost into O(files): the two whole-compilation
        // signals are computed ONCE in the pre-pass, not re-derived per file. Defaults true (no
        // pre-pass / single-file / non-sound workspace, and every internal RemoveToFixpoint
        // reconstruction), so those paths keep the full removal, byte-identical. Returning the node
        // untouched is safe — the pre-pass set is a superset of the files the rule would touch.
        if (!_hasDeadMemberCandidates)
        {
            return compilationUnit;
        }

        // CONSERVATIVE MULTI-TFM GATE (spec § 6). A multi-TFM project removes NOTHING — folding this
        // rule's whole-compilation removal signals over every per-TFM model is prohibitive at scale
        // (the measured Newtonsoft.Json regression; see the class remarks). Returning the node
        // untouched skips the fixed-point driver entirely, so no per-file diagnostic / reachability
        // work is paid on a multi-TFM file. This MUST be enforced here (not only in the per-pass
        // floor): RemoveToFixpoint reconstructs the rewriter via the single-model ctor each
        // iteration, which would otherwise lose the multi-TFM flag. A single-TFM project / single-
        // file mode (a 1-element model list) falls through to the full removal, byte-identical.
        if (_isProjectMultiTfm)
        {
            return compilationUnit;
        }

        return RemoveToFixpoint(
            compilationUnit,
            _model,
            _stringValuesOfTheRun,
            _isWorkspaceFullySound);
    }

    // The EDGE-A fixed-point driver. Each iteration runs ONE collect-and-remove pass against a
    // model bound to the CURRENT tree, then — if anything was removed — re-binds a fresh
    // model/compilation against the rewritten tree and loops, so a field newly-dead after a
    // method removal is collected on the reduced compilation and removed in this SAME invocation.
    // Terminates when a pass removes nothing (the tree is reference-unchanged) or the iteration
    // cap is hit (a backstop that should never fire — each productive pass strictly shrinks the
    // member set — logged if it does). The first pass reuses the ctor model; later passes build a
    // fresh rewriter per iteration because _model is readonly and its span-sets are per-tree. The
    // soundness flag is threaded so a non-sound workspace still vetoes every pass (RemoveOnePass's
    // floor reads it), exactly as the single-pass version did. The per-iteration rewriters use the
    // single-model ctor, so _hasDeadMemberCandidates defaults TRUE for them — correct: the driver is
    // only entered after Visit's top-level short-circuit passed (this file HAD a candidate) and only
    // re-iterates after a productive pass, so there is provably remaining work; the short-circuit
    // gates only the ONE top-level entry, never the within-file method→field cascade.
    private static CompilationUnitSyntax RemoveToFixpoint(
        CompilationUnitSyntax compilationUnit,
        SemanticModel initialModel,
        Func<IReadOnlySet<string>?>? stringValuesOfTheRun,
        bool workspaceFullySound)
    {
        var currentUnit
            = compilationUnit;

        var semanticModel
            = initialModel;

        for (
            var iteration = 0;
            iteration < MaxFixpointIterations;
            iteration++)
        {
            var reducedUnit
                = new UnusedPrivateMemberRewriter(
                    [
                        semanticModel
                    ],
                    workspaceFullySound,
                    stringValuesOfTheRun: stringValuesOfTheRun)
                    .RemoveOnePass(
                        currentUnit);

            if (ReferenceEquals(reducedUnit, currentUnit))
            {
                return currentUnit;
            }

            (
                semanticModel,
                currentUnit)
                = Rebind(
                    semanticModel,
                    reducedUnit);
        }

        FixpointCapReached();

        return currentUnit;
    }

    // One collect-and-remove pass over a single tree, deciding on the ORIGINAL nodes (the model is
    // bound to this tree, so the diagnostic / reachability spans line up). Returns the same node
    // reference UNCHANGED when nothing is removed — the floor vetoes the file, the fast path finds
    // no candidate, or no candidate clears its gates — which is the driver's fixed-point signal.
    private CompilationUnitSyntax RemoveOnePass(
        CompilationUnitSyntax compilationUnit)
    {
        // Floor gates 1 + 2, re-evaluated each iteration on the CURRENT model: a non-sound
        // workspace or any error-severity diagnostic vetoes EVERY removal in the file. (Removing
        // dead members never introduces an error, so post-first-pass this stays clean — but
        // re-checking is cheap and keeps every pass on a proven floor.) Returning the node
        // unchanged is the driver's stop signal.
        if (IsRemovalUnsafeForFile())
        {
            return compilationUnit;
        }

        _unusedFieldNameSpans
            = DiagnosticDeclaratorSpansInThisTree(
                "CS0169");

        var cs0414CandidateSpans
            = DiagnosticDeclaratorSpansInThisTree(
                "CS0414");

        // Fast path: with no CS0169/CS0414 field candidate AND no private method declared in this
        // tree, there is nothing this file could remove — skip the disabled-text walk, the
        // reachability request, and the traversal. (HasPrivateMethodDeclaration is a cheap
        // syntactic check; the costly whole-compilation reachability is only requested below, and
        // is memoized across files.)
        if (_unusedFieldNameSpans.Count == 0
            && cs0414CandidateSpans.Count == 0
            && !HasPrivateMethodDeclaration(compilationUnit))
        {
            return compilationUnit;
        }

        CollectRemovableCs0414Fields(
            compilationUnit,
            cs0414CandidateSpans);

        CollectDeadMethods(
            compilationUnit);

        if (IsNothingToRemove())
        {
            return compilationUnit;
        }

        return (CompilationUnitSyntax)base
            .Visit(
                compilationUnit);
    }

    // Floor gates 1 (workspace sound) + 2 (file binds clean). Either failing vetoes all
    // removal in the file. The attribute guard carries the type-level serialization marker,
    // so a serializer-driven type is handled per-field, not here. (The conservative multi-TFM
    // gate is enforced earlier, in Visit, so a multi-TFM file never reaches this per-pass floor.)
    private bool IsRemovalUnsafeForFile()
        => !_isWorkspaceFullySound
            || UnusedMemberSafety
                .HasErrors(
                    _model);

    // The declarator-name spans the compiler flagged with `id` (CS0169 or CS0414) in THIS
    // file's tree. Both are WHOLE-COMPILATION diagnostics (Compilation.GetDiagnostics, not the
    // per-tree SemanticModel.GetDiagnostics) — so a field used only by a sibling or #150
    // generated tree is NOT flagged and is kept. Filtered to this model's tree so the rewriter
    // only touches fields declared in the file it is rewriting.
    private HashSet<TextSpan> DiagnosticDeclaratorSpansInThisTree(
        string id)
        => _model
            .Compilation
            .GetDiagnostics()
            .Where(diagnostic => IsCsDiagnosticInThisTree(diagnostic, id))
            .Select(
                diagnostic =>
                    diagnostic
                        .Location
                        .SourceSpan)
            .ToHashSet();

    private bool IsCsDiagnosticInThisTree(
        Diagnostic diagnostic,
        string id)
        => diagnostic.Id == id
            && diagnostic.Location.SourceTree == _model.SyntaxTree;

    // Whether this tree declares any private method at all — the cheap syntactic gate that lets
    // Visit skip the whole reachability path for a file with nothing method-shaped to remove. A
    // non-private modifier set rules a method out without binding it; methods with no explicit
    // modifier default to private, so they pass (and are floor-checked properly later).
    private static bool HasPrivateMethodDeclaration(
        CompilationUnitSyntax compilationUnit)
        => compilationUnit
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Any(
                MethodMightBePrivate);

    private static bool MethodMightBePrivate(
        MethodDeclarationSyntax method)
        => !method
            .Modifiers
            .Any(
                modifier =>
                    modifier
                        .IsKind(
                            SyntaxKind.PublicKeyword)
                    || modifier
                        .IsKind(
                            SyntaxKind.InternalKeyword)
                    || modifier
                        .IsKind(
                            SyntaxKind.ProtectedKeyword));

    // Evaluates each CS0414 candidate field against the full safe-subset gate (per-member
    // floor + all-assignments-in-file + every-RHS-side-effect-free + every-write-is-a-simple-
    // statement). A field that clears it has its declarator-name span folded into the dead set
    // and its in-file assignment-STATEMENT spans recorded for VisitExpressionStatement; a field
    // that fails ANY gate is left entirely untouched (KEEP — never partial surgery).
    private void CollectRemovableCs0414Fields(
        CompilationUnitSyntax compilationUnit,
        HashSet<TextSpan> cs0414CandidateSpans)
    {
        foreach (var declarator in Cs0414Declarators(
                compilationUnit,
                cs0414CandidateSpans))
        {
            TryCollectRemovableCs0414Field(
                declarator);
        }
    }

    // The VariableDeclarators in this tree whose name span the compiler flagged CS0414.
    private static IEnumerable<VariableDeclaratorSyntax> Cs0414Declarators(
        CompilationUnitSyntax compilationUnit,
        HashSet<TextSpan> cs0414CandidateSpans)
        => compilationUnit
            .DescendantNodes()
            .OfType<VariableDeclaratorSyntax>()
            .Where(
                declarator =>
                    cs0414CandidateSpans
                        .Contains(
                            declarator
                                .Identifier
                                .Span));

    private void TryCollectRemovableCs0414Field(
        VariableDeclaratorSyntax declarator)
    {
        if (_model
                .GetDeclaredSymbol(
                    declarator) is not IFieldSymbol fieldSymbol)
        {
            return;
        }

        if (!PassesPerMemberFloor(
            declarator
                .Identifier
                .ValueText,
            fieldSymbol))
        {
            return;
        }

        if (WouldOrphanAPrimaryConstructorParameter(declarator))
        {
            return;
        }

        if (!UnusedMemberSafety
            .AllAssignmentsInDeclaringFile(
                fieldSymbol,
                _model))
        {
            return;
        }

        // Every write to the field, in this file, must be a removable simple case (an
        // initializer, or a standalone `_x = pure;` statement). RemovableAssignmentStatementSpans
        // returns null the moment one is not — a side-effecting RHS, a sub-expression assignment,
        // a for-initializer, a ref/out write — in which case the field is KEPT.
        if (RemovableAssignmentStatementSpans(
                fieldSymbol) is not { } assignmentStatementSpans)
        {
            return;
        }

        _unusedFieldNameSpans
            .Add(
                declarator
                    .Identifier
                    .Span);

        _deadAssignmentStatementSpans
            .UnionWith(
                assignmentStatementSpans);
    }

    // The spans of the in-file ExpressionStatements to delete alongside the declarator, or null
    // if the field is NOT cleanly removable. A field reaching here is CS0414 (assigned, never
    // read) with all writes in this file. Each write must be either the field's own initializer
    // (removed with the declarator — only its RHS purity is checked) or a SimpleAssignment that
    // is the whole of an ExpressionStatement with a side-effect-free RHS. Any other write shape
    // (compound, sub-expression, for-initializer, ref/out) → null (KEEP).
    private HashSet<TextSpan>? RemovableAssignmentStatementSpans(
        IFieldSymbol fieldSymbol)
    {
        HashSet<TextSpan> statementSpans
            = new();

        if (!InitializerIsRemovable(
            fieldSymbol))
        {
            return null;
        }

        foreach (var assignment in InThisTreeAssignmentsTo(fieldSymbol))
        {
            if (!AssignmentIsRemovableStatement(
                assignment))
            {
                return null;
            }

            statementSpans
                .Add(
                    assignment.Parent!.Span);
        }

        return statementSpans;
    }

    // The field's own initializer (if any) is removed together with the declarator, so it is
    // removable iff its RHS is side-effect-free. A field with no initializer is trivially fine.
    private bool InitializerIsRemovable(
        IFieldSymbol fieldSymbol)
        => FieldInitializer(
            fieldSymbol) is not { } initializer
            || UnusedMemberSafety
                .IsSideEffectFree(
                    initializer.Value,
                    _model);

    // The field's initializer value clause in this tree, or null when the field is uninitialised.
    private static EqualsValueClauseSyntax? FieldInitializer(
        IFieldSymbol fieldSymbol)
        => fieldSymbol
            .DeclaringSyntaxReferences
            .Select(syntaxReference => syntaxReference.GetSyntax())
            .OfType<VariableDeclaratorSyntax>()
            .Select(variableDeclarator => variableDeclarator.Initializer)
            .FirstOrDefault(initializer => initializer is not null);

    // Every assignment-EXPRESSION to the field in this file's tree (simple `=` only reaches a
    // removable field — a compound `+=` reads the field, so CS0414 never fires for one). The
    // model is bound to this tree, so binding each LHS is valid.
    private IEnumerable<AssignmentExpressionSyntax> InThisTreeAssignmentsTo(
        IFieldSymbol fieldSymbol)
        => _model
            .SyntaxTree
            .GetRoot()
            .DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Where(
                assignment => AssignmentTargetsField(assignment, fieldSymbol));

    private bool AssignmentTargetsField(
        AssignmentExpressionSyntax assignment,
        IFieldSymbol fieldSymbol)
        => _model
            .GetSymbolInfo(
                assignment.Left)
            .Symbol is IFieldSymbol boundField
            && SymbolEqualityComparer
                .Default
                .Equals(
                    boundField.OriginalDefinition,
                    fieldSymbol.OriginalDefinition);

    // A field assignment is a removable simple case only when the assignment is the WHOLE of an
    // ExpressionStatement that itself sits DIRECTLY in a block (`{ … _x = …; … }`) — not a
    // sub-expression (`_y = (_x = 5)`), not a for/while initializer, and NOT the braceless body
    // of a control statement (`if (c) _x = 5;`, `else …`, `while …`, `using …`, a labeled
    // statement, a switch section). Dropping a braceless body would force the parent's `.Update`
    // with a null statement slot (a crash); dropping a switch-section statement would silently
    // delete it. Requiring a BlockSyntax parent confines removal to the one safe shape — and a
    // field with any non-block write fails this gate, so the whole field is KEPT. The RHS must
    // also be side-effect-free.
    private bool AssignmentIsRemovableStatement(
        AssignmentExpressionSyntax assignment)
        => assignment
            .Parent is ExpressionStatementSyntax
        {
            Parent: BlockSyntax
        }
            && UnusedMemberSafety
                .IsSideEffectFree(
                    assignment.Right,
                    _model);

    // Records the identifier-token span of every dead private method declared in this tree: one
    // the whole-compilation reachability proved unreachable from a live anchor AND that clears the
    // per-member floor (private removable shape, not attribute-protected, not named in disabled
    // #if text). The reachability index is memoized on _model.Compilation — one walk shared across
    // every file of the project — so a cross-file/cross-partial dead cluster resolves with each
    // file dropping its own members, idempotently.
    private void CollectDeadMethods(
        CompilationUnitSyntax compilationUnit)
    {
        var compilationUsageIndex
            = UsageIndex();

        foreach (var method in compilationUnit
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>())
        {
            TryCollectDeadMethod(
                compilationUsageIndex,
                method);
        }
    }

    private void TryCollectDeadMethod(
        CompilationUsageIndex compilationUsageIndex,
        MethodDeclarationSyntax method)
    {
        if (_model
                .GetDeclaredSymbol(
                    method) is not { } methodSymbol)
        {
            return;
        }

        if (compilationUsageIndex.IsLive(methodSymbol))
        {
            return;
        }

        if (!PassesPerMemberFloor(
            method
                .Identifier
                .ValueText,
            methodSymbol))
        {
            return;
        }

        if (WouldOrphanAPrimaryConstructorParameter(method))
        {
            return;
        }

        _deadMethodNameSpans
            .Add(
                method
                    .Identifier
                    .Span);
    }

    // The per-member floor shared by the CS0169, CS0414, and method paths: a private removable
    // SHAPE, not attribute-protected, and its name not referenced from inactive #if text this pass
    // cannot see. (Floor gates 1+2 are file-wide and checked once in Visit.) Generalised to
    // ISymbol so the method path (a private method protected by [Fact]/[ModuleInitializer], or
    // named in disabled text) is gated by the SAME guards as a field.
    /// <summary>
    /// VETO (#308, corpus preview 2026-08-28): removing this member must never
    /// mint a NEW diagnostic. A member body can hold the LAST reference to a
    /// primary-constructor parameter (only primary-ctor parameters are in
    /// scope inside member bodies, so any constructor-owned parameter symbol
    /// resolved here is one); this rewriter cannot remove parameters, so the
    /// removal would surface CS9113 — a warnings-as-errors build break
    /// (InvitationController.requestUiLocalesParser). Same doctrine as the
    /// half-in-half-out conditional-directive veto: a safe false-negative,
    /// the member stays. Fields newly orphaned by a removal are NOT vetoed —
    /// the fixpoint driver cascade-removes them.
    /// </summary>
    private bool WouldOrphanAPrimaryConstructorParameter(
        SyntaxNode candidate)
    {
        foreach (var identifier in candidate
                .DescendantNodes()
                .OfType<IdentifierNameSyntax>())
        {
            if (_model
                    .GetSymbolInfo(
                        identifier)
                    .Symbol is not IParameterSymbol parameter)
            {
                continue;
            }

            if (parameter
                    .ContainingSymbol is not IMethodSymbol
                {
                    MethodKind: MethodKind.Constructor
                })
            {
                continue;
            }

            if (!ParameterIsReferencedOutside(
                candidate,
                parameter))
            {
                return true;
            }
        }

        return false;
    }

    private bool ParameterIsReferencedOutside(
        SyntaxNode candidate,
        IParameterSymbol parameter)
    {
        foreach (var identifier in candidate
                .SyntaxTree
                .GetRoot()
                .DescendantNodes()
                .OfType<IdentifierNameSyntax>())
        {
            if (candidate.Span.Contains(identifier.Span))
            {
                continue;
            }

            if (!string
                .Equals(
                    identifier
                        .Identifier
                        .ValueText,
                    parameter.Name,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (SymbolEqualityComparer
                .Default
                .Equals(
                    _model
                        .GetSymbolInfo(
                            identifier)
                        .Symbol,
                    parameter))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsNothingToRemove()
        => _unusedFieldNameSpans.Count == 0
            && _deadAssignmentStatementSpans.Count == 0
            && _deadMethodNameSpans.Count == 0;

    // Re-binds a fresh SemanticModel against the rewritten tree by swapping the stale tree for it
    // inside the same Compilation — the SAME technique SemanticRewriterPipeline.Rebind uses
    // between passes, so the re-collected CS0169/CS0414 and reachability see the reduced member
    // set. (A new compilation means CompilationUsageIndex computes a fresh reachability index for
    // it — correct: the dead set must reflect the post-removal trees.)
    // The rewritten unit goes back into a tree with the stale tree's parse options and path
    // (TreeOrigin), so the next pass binds at the project's language version; the caller goes on
    // with the returned unit, the one the model is bound to.
    private static (SemanticModel Model, CompilationUnitSyntax Unit) Rebind(
        SemanticModel model,
        CompilationUnitSyntax rewrittenUnit)
    {
        var unit
            = TreeOrigin
                .Restore(
                    model.SyntaxTree,
                    rewrittenUnit);

        return (
            model
                .Compilation
                .ReplaceSyntaxTree(
                    model.SyntaxTree,
                    unit.SyntaxTree)
                .GetSemanticModel(
                    unit.SyntaxTree),
            unit);
    }

    // The iteration backstop tripped — emit a debug diagnostic (no-op in Release; Csf.Layout has
    // no production logging facility, so stderr noise is the wrong channel) and let the driver
    // return the current tree. Reaching here means the cascade did not converge in
    // MaxFixpointIterations passes, which no real same-file cascade should.
    private static void FixpointCapReached()
        => System
            .Diagnostics
            .Debug
            .WriteLine(
                $"UnusedPrivateMemberRewriter: removal did not converge within {MaxFixpointIterations} iterations; returning the current tree.");

    public override SyntaxNode? VisitExpressionStatement(
        ExpressionStatementSyntax node)
    {
        // Drop a CS0414 dead field's assignment statement (`_x = 5;`). The span set was computed
        // against the ORIGINAL tree in Visit, so the original node's span is the key. Returning
        // null removes the statement and the renderer collapses any resulting spacing. Directive
        // trivia is rescued or vetoes the drop, like every removal (#263).
        if (_deadAssignmentStatementSpans
                .Contains(
                    node.Span)
            && TryStashRelocatableDirectives(node))
        {
            return null;
        }

        return base
            .VisitExpressionStatement(
                node);
    }

    public override SyntaxNode? VisitFieldDeclaration(
        FieldDeclarationSyntax node)
    {
        // Decide on the ORIGINAL node (its spans are the ones the diagnostic was reported against
        // and the model is bound to). A field has nothing inner for a sibling pass to rewrite in
        // this slice, so visiting it first is unnecessary — keep the survivors from the original
        // declarators directly.
        var deadDeclarators
            = node
                .Declaration
                .Variables
                .Where(
                    IsRemovableDeadDeclarator)
                .ToList();

        if (deadDeclarators.Count == 0)
        {
            // Early return skips token descent, so drain any pending relocated
            // directives here — otherwise they would drift past this field.
            return WithPendingRelocatedDirectives(
                node);
        }

        if (deadDeclarators.Count == node.Declaration.Variables.Count
            && TryStashRelocatableDirectives(node))
        {
            // Every declarator is dead → drop the whole field (its own leading doc-comment
            // and blank lines go with it). Returning null removes the node from its parent's
            // member list; the renderer collapses any resulting spacing. Directive trivia is
            // rescued or vetoes the drop (#263).
            return null;
        }

        if (deadDeclarators.Count == node.Declaration.Variables.Count)
        {
            // Unrelocatable conditional machinery in the trivia — keep the field (#263).
            return WithPendingRelocatedDirectives(
                node);
        }

        // Some-but-not-all declarators dead → keep the field, drop only the dead ones. In
        // production this branch is unreachable: SplitVariableDeclarationRewriter runs in
        // CSharpDocBuilder.Rewrite BEFORE the semantic pipeline, so this rewriter only ever
        // sees single-declarator fields. The partial-survivor path is defensive, exercised by
        // the direct-rewriter unit test.
        return WithPendingRelocatedDirectives(
            FieldWithOnlySurvivors(
                deadDeclarators,
                node));
    }

    // A declarator is removable when its name span is in the dead set (CS0169, or a CS0414 field
    // already cleared in Visit) AND the field clears every per-member floor gate.
    private bool IsRemovableDeadDeclarator(
        VariableDeclaratorSyntax declarator)
    {
        if (!_unusedFieldNameSpans
            .Contains(
                declarator
                    .Identifier
                    .Span))
        {
            return false;
        }

        return _model
            .GetDeclaredSymbol(
                declarator) is IFieldSymbol fieldSymbol
            && PassesPerMemberFloor(
                declarator
                    .Identifier
                    .ValueText,
                fieldSymbol);
    }

    private bool PassesPerMemberFloor(
        string identifierText,
        ISymbol member)
    {
        if (!UnusedMemberSafety
            .IsRemovableShape(
                member,
                _model))
        {
            return false;
        }

        if (UnusedMemberSafety.IsProtectedByAttribute(member))
        {
            return false;
        }

        // A string of the compilation, or of the run, equal to the name may reach the member by
        // reflection (`GetField("_secret", …)`); the usage index anchors such a method, and a
        // field is kept here.
        if (UsageIndex().IsNamedByAString(identifierText))
        {
            return false;
        }

        // Inactive #if text of any file of the compilation that names it may use it; the usage
        // index anchors such a method, so what it calls stays too, and a field is kept here.
        return !UsageIndex()
            .IsNamedInDisabledText(
                identifierText);
    }

    // The compilation's usage index, with the strings of the run's other compilations when the
    // workspace provides them.
    private CompilationUsageIndex UsageIndex()
        => CompilationUsageIndex
            .ForCompilation(
                _model.Compilation,
                _stringValuesOfTheRun
                    ?.Invoke());

    // The early-return counterpart of the VisitToken drain: a node returned
    // WITHOUT token descent adopts the pending directives into its leading
    // trivia so they cannot drift past it.
    private TNode WithPendingRelocatedDirectives<TNode>(
        TNode node)
        where TNode : SyntaxNode
    {
        if (_pendingRelocatedDirectives.Count == 0)
        {
            return node;
        }

        var relocated
            = node
                .WithLeadingTrivia(
                    _pendingRelocatedDirectives
                        .Concat(
                            node.GetLeadingTrivia()));

        _pendingRelocatedDirectives
            .Clear();

        return relocated;
    }

    // The original field rebuilt with the dead declarators removed and the rest untouched.
    // SeparatedList re-derives the comma separators for the surviving variables.
    private static FieldDeclarationSyntax FieldWithOnlySurvivors(
        IReadOnlyCollection<VariableDeclaratorSyntax> deadDeclarators,
        FieldDeclarationSyntax node)
    {
        var survivors
            = node
                .Declaration
                .Variables
                .Where(
                    variable =>
                        !deadDeclarators
                            .Contains(
                                variable));

        return node
            .WithDeclaration(
                node
                    .Declaration
                    .WithVariables(
                        SeparatedList(
                            survivors)));
    }

    public override SyntaxNode? VisitMethodDeclaration(
        MethodDeclarationSyntax node)
    {
        // Drop a dead private method. The dead set was decided in Visit against the ORIGINAL tree
        // (the model is bound to it, and the reachability index resolved over it), so the original
        // node's identifier span is the key. Returning null removes the method from its parent's
        // member list — its own leading doc-comment and blank lines go with it — and the renderer
        // collapses any resulting spacing, leaving no stranded comment or double blank line. A whole
        // dead cluster (every member of it in _deadMethodNameSpans) is dropped in this one pass, so
        // re-running is a no-op. Directive trivia is rescued or vetoes the drop (#263).
        if (_deadMethodNameSpans
                .Contains(
                    node
                        .Identifier
                        .Span)
            && TryStashRelocatableDirectives(node))
        {
            return null;
        }

        return base
            .VisitMethodDeclaration(
                node);
    }

    // --- directive rescue (#263) -------------------------------------------------------
    // Collects the directive trivia of a node about to be removed. A
    // `#region`/`#endregion` pair FULLY CONTAINED in the removal cancels — the
    // pair disappears with the code it wrapped, leaving no empty husk. A
    // region directive whose partner lives OUTSIDE the node is queued for
    // relocation onto the next surviving token, keeping the file's pairing
    // balanced. Conditional directives (#if/#elif/#else/#endif) change
    // compilation activity, so relocating them is not provably
    // meaning-preserving: a group fully contained in the node drops with it
    // (its code is gone anyway), but any half-in-half-out group VETOES the
    // removal (returns false; the member stays — a safe false-negative).
    // Self-contained directives (#pragma, #line …) drop with the member, the
    // pre-#263 behaviour.
    private bool TryStashRelocatableDirectives(
        SyntaxNode node)
    {
        List<SyntaxTrivia> relocatable
            = [];

        List<int> openRegionIndexes
            = [];

        var openConditionals
            = 0;

        foreach (var trivia in node
                .DescendantTrivia())
        {
            if (!trivia
                .IsDirective)
            {
                continue;
            }

            switch (trivia.Kind())
            {
                case SyntaxKind.RegionDirectiveTrivia:
                {
                    openRegionIndexes
                        .Add(
                            relocatable.Count);

                    relocatable
                        .Add(
                            trivia);

                    break;
                }
                case SyntaxKind.EndRegionDirectiveTrivia
                    when openRegionIndexes.Count > 0:
                {
                    // Matched inside the removal — cancel the pair. The open
                    // region is always the newest relocatable entry (regions
                    // nest; nothing else is appended while one is open), so
                    // earlier indexes stay valid.
                    relocatable
                        .RemoveAt(
                            openRegionIndexes[^1]);

                    openRegionIndexes
                        .RemoveAt(
                            openRegionIndexes.Count - 1);

                    break;
                }
                case SyntaxKind.EndRegionDirectiveTrivia:
                {
                    relocatable
                        .Add(
                            trivia);

                    break;
                }
                case SyntaxKind.IfDirectiveTrivia:
                {
                    openConditionals++;

                    break;
                }
                case SyntaxKind.EndIfDirectiveTrivia when openConditionals > 0:
                {
                    openConditionals--;

                    break;
                }
                case SyntaxKind.EndIfDirectiveTrivia:
                case SyntaxKind.ElifDirectiveTrivia when openConditionals == 0:
                case SyntaxKind.ElseDirectiveTrivia when openConditionals == 0:
                {
                    // Half of a conditional group whose other half lives
                    // outside the node — removal would orphan it.
                    return false;
                }
            }
        }

        if (openConditionals != 0)
        {
            // An `#if` opened here closes outside the node.
            return false;
        }

        _pendingRelocatedDirectives
            .AddRange(
                relocatable);

        return true;
    }

    // Re-attaches rescued directives ahead of the first token visited after
    // the removal — the next surviving member, or the containing type's close
    // brace when the removed member was last. Rescued directives each carry
    // their own end-of-line, so prepending keeps the following token's
    // indentation intact.
    public override SyntaxToken VisitToken(
        SyntaxToken token)
    {
        var visited
            = base
                .VisitToken(
                    token);

        if (_pendingRelocatedDirectives.Count == 0
            || visited
                .IsKind(
                    SyntaxKind.None))
        {
            return visited;
        }

        var relocated
            = visited
                .WithLeadingTrivia(
                    _pendingRelocatedDirectives
                        .Concat(
                            visited.LeadingTrivia));

        _pendingRelocatedDirectives
            .Clear();

        return relocated;
    }
}
