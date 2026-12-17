using Csf.Domain;
using Csf.Io;
using Csf.Layout;
using Csf.Layout.Rewriters;
using Csf.Layout.Rewriters.Semantic;
using Csf.Render;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

public enum FormatStatus
{
    Changed,
    Errored,
    NoChange,
}

/// <summary>
/// Outcome of formatting one file. <see cref="Warnings"/> carries the non-fatal
/// advisory messages the semantic pipeline collected (spec § 12) — e.g. a public
/// member a naming rewriter declined to rename — for the CLI to surface to the user.
/// <see cref="FormattedText"/> is the final formatted text when the caller requests
/// it via <c>captureText: true</c> in <see cref="FormatRunner.FormatAsync"/>; null
/// otherwise. The daemon uses this to return formatted text to the client without
/// writing the file.
/// </summary>
public sealed record FormatResult(
    string Path,
    FormatStatus Status,
    string? ErrorMessage = null,
    string? FormattedText = null,
    IReadOnlyList<string>? Warnings = null,
    WhitespaceOptions? Whitespace = null)
{
    public IReadOnlyList<string> Warnings { get; init; }
        = Warnings
            ?? [];
}

/// <summary>
/// Orchestrates a single file through the pipeline:
///   read → parse → CSharpDocBuilder → DocRenderer → round-trip-check → write/check.
/// </summary>
public sealed class FormatRunner
{
    // Upper bound on the per-file fixpoint loop (#251). The transform iterates until its
    // rendered output is byte-stable; a well-behaved file reaches that in 1 pass (already
    // conformant) or 2 (a syntactic rewrite enabling a semantic rule, e.g. brace-then-
    // flatten-else). 5 leaves generous slack for chained interactions while bounding a file
    // that oscillates (a separate latent bug) — which then keeps its last output plus a
    // non-fatal advisory rather than looping forever.
    // Rounds of branch passes (spec § 14) before csf gives up on a file's #if branches
    // settling and keeps the default configuration's output.
    private const int MaxBranchRounds
        = 3;

    private const int MaxFixpointPasses
        = 5;

    private readonly bool _isMemberReorderEnabled;

    private readonly CsfConfigResolver? _resolver;

    /// <summary>
    /// <paramref name="memberReorderEnabled"/> is the RUN-level member-reorder flag:
    /// false when ANY in-scope file's <c>.editorconfig</c> set
    /// <c>csf_reorder_members = false</c>, which skips BOTH per-file member-reorder passes.
    /// It defaults to true so every existing caller stays byte-identical to today.
    /// <paramref name="resolver"/> supplies each file's <see cref="CsfOptions"/> from
    /// <c>.editorconfig</c>, or null to use <see cref="CsfOptions.Default"/> for every
    /// file (the default — byte-identical to csf's unconfigured behavior).
    /// </summary>
    public FormatRunner(
        bool memberReorderEnabled = true,
        CsfConfigResolver? resolver = null)
    {
        _isMemberReorderEnabled
            = memberReorderEnabled;

        _resolver
            = resolver;
    }

    /// <summary>
    /// Formats one file. <paramref name="presuppliedSource"/>, when non-null, is the
    /// text the whole-set parameter-reorder pre-pass produced for this file — the
    /// formatter parses that instead of re-reading the file, so the pre-pass's
    /// cross-file reorder feeds the per-file pipeline. Change detection still compares
    /// the final output to the ORIGINAL on-disk text, so <c>--check</c> reports a file
    /// the pre-pass would alter even though the pre-pass itself never writes.
    /// <paramref name="captureText"/> causes the finalized text to be captured in
    /// <see cref="FormatResult.FormattedText"/> instead of being written to disk.
    /// The daemon sets this to true so it can return the text to the client.
    /// <paramref name="alreadyRead"/>, when non-null, is the file as the caller read it
    /// (the daemon's clean-file memo hashes it before deciding to format): it is formatted
    /// instead of a second read, so the memo's key names exactly the bytes formatted.
    /// </summary>
    public async Task<FormatResult> FormatAsync(
        bool checkOnly,
        string path,
        bool captureText = false,
        string? presuppliedSource = null,
        bool useWorkspace = true,
        SourceFile? alreadyRead = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var sourceFile
                = alreadyRead
                    ?? await SourceFileReader
                        .ReadAsync(
                            path,
                            cancellationToken);

            var originalText
                = sourceFile
                    .Text;

            var inputText
                = presuppliedSource
                    ?? originalText;

            // csf's own off-switch (spec § 15): `// @csformat-skip` before the file's first
            // token leaves the whole file untouched. The parameter reorder already left it
            // alone (ReorderPlanner blocks whatever a skipped file declares or calls), so any
            // text the pre-pass supplied for it is the member reorder's and is dropped too.
            if (FormatSkipMarker.IsPresent(originalText))
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange);
            }

            // Per-file .editorconfig config. A null resolver (the common path:
            // `new FormatRunner()`) yields CsfOptions.Default — an empty DisabledRuleIds and
            // default whitespace (Space/4) — so the rewrite and render are byte-identical to today.
            var csfOptions
                = _resolver
                    ?.For(
                        path)
                    ?? CsfOptions.Default;

            // Generated files are never formatted (spec § 15): the `.editorconfig` key
            // `generated_code` decides, or else the file's name or `<auto-generated>` header
            // does (GeneratedCode). As for a skipped file, the parameter reorder already left
            // it alone (ReorderPlanner blocks whatever a generated file declares or calls), so
            // any text the pre-pass supplied for it is dropped too.
            if (GeneratedCode
                .IsGenerated(
                    csfOptions.RawKeys,
                    path,
                    originalText))
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange);
            }

            // csf keeps the file's own line endings (see LineEndings): the pipeline runs on
            // LF text and the file's kind is restored when the output is finalized, so a
            // Windows (CRLF) checkout formats exactly like a Linux (LF) one. `end_of_line`
            // only decides for a file with no line break yet. A file mixing kinds is left
            // alone.
            var lineEndingStyle
                = LineEndings
                    .Detect(
                        inputText);

            if (lineEndingStyle == LineEndingStyle.Mixed)
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange,
                    Warnings: [
                        """left unchanged: the file mixes line endings (CRLF and LF, or a lone CR); csf keeps each file's own line endings and cannot tell which this file means""",
                    ]);
            }

            var whitespace
                = csfOptions
                    .Whitespace with
                {
                    LineEnding
                        = LineEndings
                            .Effective(
                                csfOptions
                                    .Whitespace
                                    .LineEnding,
                                lineEndingStyle),
                };

            var pipelineText
                = LineEndings
                    .ForPipeline(
                        lineEndingStyle,
                        inputText);

            // Build the SemanticModel only when there is semantic-aware work for
            // CSharpDocBuilder.Rewrite to do — reorder, or at least one enabled
            // SemanticRewriterPipeline rule. Otherwise the bind is pure waste:
            // Rewrite short-circuits the entire semantic pipeline (var-settle pass,
            // newspaper member-reorder pass, the cleanup rules) when the model is
            // null. Independent of useWorkspace: when no workspace is published,
            // SemanticModelProvider.ForSingleTree returns the BCL-only fallback
            // compilation. Each rewriter has its own safety floor that makes
            // BCL-fallback sound (UnusedUsingRewriter.HasErrors keeps all usings on
            // any error-severity diagnostic; rename rewriters use positive-proof
            // gates); see #205 design doc § 1.3.
            //
            // Correctness: SemanticRewriterPipeline.RuleIds uses all version-gate flags
            // true (maximum rule set), so it is conservatively safe — if it reports an
            // empty active set, every rule is disabled regardless of language version;
            // if non-empty, we build the model (possibly unnecessarily on an old-C# file,
            // but never wrongly skip it).
            //
            // Computed ONCE here, before the fixpoint loop (#251): semantic-need,
            // the extra-TFM models, the host-fallback floor, and the version gates are
            // all PER-PROJECT — they key on the file's path within the workspace and on
            // useWorkspace, not on the iterated text — so they stay constant across
            // passes. Only parse → TodoAuthor → bind primary model → Rewrite → Build →
            // Render re-run per pass (see FormatOnce).
            var semanticModelNeeded
                = _isMemberReorderEnabled
                    || SemanticRewriterPipeline
                        .RuleIds(
                            csfOptions.DisabledRuleIds)
                        .Count
                        > 0;

            // Pass the file path so SemanticModelProvider.ForSingleTree can match this
            // tree to the workspace's per-file compilation (full project graph) instead
            // of falling back to the BCL-only model. Without a FilePath, the workspace
            // lookup keys nothing and rewriters see no project references. Parsed once
            // here both for the FIRST-iteration parse-error gate (a parse error returns
            // ParseErrorResult exactly as before) AND to seed the per-project flags
            // below, which key on the tree's FilePath, not its content.
            //
            // The passes that bind parse at the language version the file's project compiles it
            // at, so the tree the semantic rules bind carries it: Roslyn binds a tree at the tree's
            // own version, and its default is its newest, under which older code reads differently
            // (from C# 14, `field` in an accessor is the property's backing field). Null in
            // single-file mode, where csf keeps Roslyn's default.
            var defaultParseOptions
                = useWorkspace
                    && SemanticModelProvider
                        .LanguageVersionFor(
                            path) is { } languageVersion
                    ? CSharpParseOptions
                        .Default
                        .WithLanguageVersion(
                            languageVersion)
                    : null;

            var syntaxTree
                = CSharpSyntaxTree
                    .ParseText(
                        pipelineText,
                        cancellationToken: cancellationToken,
                        options: defaultParseOptions,
                        path: path);

            var parseErrors
                = ParseErrors(
                    syntaxTree,
                    cancellationToken);

            // Text the project's version cannot parse is code its build never compiles at that
            // version, such as a C# 14 extension block in an #else branch the build turns off. Such
            // a file is parsed at Roslyn's newest version to format it, but csf cannot read it as
            // its build does, so no semantic rule touches it: the newest parse reads some text
            // otherwise even when bound at the project's version (from C# 14, `field` in an
            // accessor is the property's backing field).
            if (parseErrors.Count > 0
                && defaultParseOptions is not null)
            {
                defaultParseOptions
                    = null;

                semanticModelNeeded
                    = false;

                syntaxTree
                    = CSharpSyntaxTree
                        .ParseText(
                            pipelineText,
                            cancellationToken: cancellationToken,
                            path: path);

                parseErrors
                    = ParseErrors(
                        syntaxTree,
                        cancellationToken);
            }

            if (parseErrors.Count > 0)
            {
                return ParseErrorResult(
                    parseErrors,
                    path,
                    syntaxTree);
            }

            // A whole-file `#if SYMBOL` wrap parses CLEANLY as an empty compilation unit +
            // disabled trivia: the default configuration (no symbols defined) has nothing to
            // format in it. Until 2026-12-12 such a file was left unformatted (#306: 23 corpus files,
            // `#if FEATURE_X`); now the branch passes below format its body under a symbol set
            // that turns it on, and only a body no set can turn on is left as written.
            var entirelyInactive
                = IsEntirelyInactiveFile(
                    syntaxTree);

            var branchConfigurations
                = BranchConfigurations
                    .For(
                        syntaxTree
                            .GetRoot(
                                cancellationToken));

            if (entirelyInactive
                && branchConfigurations.Count == 0)
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange,
                    Warnings: [
                        """left unchanged: the file's entire body is inactive with no symbols defined (whole-file #if wrap), and no symbol set its #if conditions use turns it on""",
                    ]);
            }

            var inputs
                = ResolvePassInputs(
                    branchConfigurations,
                    csfOptions,
                    defaultParseOptions,
                    path,
                    presuppliedSource,
                    semanticModelNeeded,
                    syntaxTree,
                    useWorkspace,
                    cancellationToken);

            // Bounded fixpoint loop (#251). csf's per-file transform was not idempotent in
            // one pass: a SYNTACTIC rewrite (e.g. CaseBodyBraceRewriter braces a case body)
            // can enable a SEMANTIC rule (RedundantElse, NullCheckToPattern) that already ran
            // earlier in the SAME pass, so format(format(x)) != format(x) (it converged in 2).
            // Iterate the transform until the rendered text is byte-stable: the result is then
            // a single-pass fixed point — one csf run leaves a file that --check accepts.
            //
            // Early exit (perf-critical): an already-conformant file renders to itself on the
            // FIRST FormatOnce, so the loop breaks after exactly one pass — the --check /
            // already-formatted hot path is unchanged. The existing in-builder idempotency
            // guards (SplitVariableDeclaration pre-split, var-vs-explicit settle, newspaper
            // settle) keep the common 2-pass cases converging in one extra pass.
            //
            // The FINAL FormatOnce's rewritten tree and warnings are the ones carried forward:
            // FinishAsync runs on the FIXED POINT. (RoundTripCheck runs
            // per-pass INSIDE the loop — see below — so a failing pass falls back before its
            // output can be laundered by a later pass.)
            //
            // Seed pass 1 with the RAW text — NOT newline-normalized. This is load-bearing
            // for the round-trip safety net, not a mere nicety: the per-pass RoundTripCheck
            // compares the LF-rendered output to the pass's REWRITTEN tree, and that tree must
            // carry the ORIGINAL line endings for the check to catch the known XML-doc
            // `XmlTextLiteralNewLineToken` renderer issue. On a CRLF file the rewritten tree's
            // XML newline token is `\r\n` while the render emits `\n`; the mismatch fails the
            // check and the file falls back to reorder-only — exactly as single-pass
            // csf does. LF-normalizing the seed (an earlier perf shortcut) silently DISARMED
            // that net: the normalized tree's XML newline is already `\n`, so the broken output
            // round-trips clean and the file gets fully reformatted, laundering the rejection.
            // The one-pass early-exit on CRLF-conformant inputs is preserved by comparing
            // newline-INSENSITIVELY for convergence (see the loop); FinalizeWhitespace still
            // restores the file's resolved line ending on write.
            var text
                = pipelineText;

            CompilationUnitSyntax compilationUnitSyntax
                = null!;

            IReadOnlyList<string> warnings
                = [];

            var reachedFixedPoint
                = false;

            // Round-trip is gated PER PASS, inside the loop, not once on the final fixed
            // point (#251 / #251-fix). A single post-loop check launders failures: if pass 1
            // renders non-round-tripping output (e.g. the XML-doc `XmlTextLiteralNewLineToken`
            // renderer issue), feeding that already-changed text to pass 2 can produce output
            // that DOES round-trip — bypassing the safety rejection and fully reformatting a
            // file single-pass csf safely rejects. So we check each pass's output against ITS
            // OWN rewritten tree; the FIRST failure stops the loop and falls through to the
            // existing reorder-only fallback, exactly as single-pass csf does today.
            var roundTripFailed
                = false;

            // The failing pass's reason / output / rewritten tree, captured for the fallback
            // (mirrors what the old post-loop block read from `reason`/`formatted`/
            // `compilationUnitSyntax`). `formatted` defaults to the seed and is overwritten
            // each successful pass, so the success path past the loop sees the fixed point.
            string? reason
                = null;

            var formatted
                = text;

            if (entirelyInactive)
            {
                reachedFixedPoint
                    = true;
            }
            else
            {
                var defaultConfiguration
                    = RunToFixedPoint(
                        branchPass: false,
                        inputs: inputs,
                        parseOptions: defaultParseOptions,
                        runTodoAuthor: true,
                        startText: text);

                compilationUnitSyntax
                    = defaultConfiguration
                        .RewrittenRoot;

                formatted
                    = defaultConfiguration
                        .Formatted;

                warnings
                    = defaultConfiguration
                        .Warnings;

                reachedFixedPoint
                    = defaultConfiguration
                        .ReachedFixedPoint;

                roundTripFailed
                    = defaultConfiguration
                        .RoundTripFailed;

                reason
                    = defaultConfiguration
                        .Reason;
            }

            if (!roundTripFailed
                && reachedFixedPoint)
            {
                (
                    formatted,
                    warnings)
                    = WithEveryBranchFormatted(
                        checkDefault: !entirelyInactive,
                        defaultFormatted: formatted,
                        defaultWarnings: warnings,
                        inputs: inputs);
            }

            // Round-trip failed on some pass: fall back to the reorder-only path
            // using that pass's output/tree, exactly as single-pass csf does. No fixed-point /
            // non-convergence advisory applies — we never accepted the reformat.
            if (roundTripFailed)
            {
                MaybeDumpRoundTripFailureArtifacts(
                    formatted,
                    path,
                    compilationUnitSyntax);

                var failure
                    = $"round-trip check failed: {reason}";

                // The per-file pipeline produced unsafe output, but the pre-pass
                // reorder text (`presuppliedSource`) IS safe — the pre-pass has its own
                // correctness guarantees (declarations and call sites rewrite atomically
                // per the safety gate; the pre-pass parses and round-trip-checks its own
                // output). Writing the pre-pass text keeps the cross-file call sites
                // consistent with reordered declarations even when a later semantic
                // rewriter mangles the same file. The file still counts as ERRORED: it
                // holds the reorder but not the reformat, a `--check` on it fails the
                // same round-trip check, and a run that merely warned here exited 0,
                // hiding the failure from CI and hooks. The message says what was
                // written so the user knows the file is not formatted.
                if (presuppliedSource is not null
                    && presuppliedSource != originalText)
                {
                    if (checkOnly
                        || captureText)
                    {
                        return new FormatResult(
                            path,
                            FormatStatus.Errored,
                            failure);
                    }

                    await WriteFinalizedAsync(
                        FinalizeWhitespace(
                            pipelineText,
                            whitespace),
                        path,
                        whitespace,
                        cancellationToken);

                    return new FormatResult(
                        path,
                        FormatStatus.Errored,
                        $"{failure}; wrote the reorder output only, the file could not be formatted");
                }

                return new FormatResult(
                    path,
                    FormatStatus.Errored,
                    failure);
            }

            // Past here every accepted pass round-tripped (`formatted` holds the fixed point,
            // or the last pass's output if the cap was hit). A file that never reached a fixed
            // point within the cap is a separate latent oscillation bug — do NOT crash. Surface
            // a non-fatal advisory so it is visible, exactly like the other § 12 advisories.
            if (!reachedFixedPoint)
            {
                warnings =
                [
                    ..warnings,
                    $"{path}: formatter did not reach a fixed point in {MaxFixpointPasses} passes; output may differ on re-format"
                ];
            }

            // The per-pass round-trip check ran on the LF `formatted` (its reparse is
            // compared trivia-for-trivia to the LF rewritten tree). ONLY NOW, past that
            // gate, apply the file's resolved line ending / final-newline serialization —
            // converting to CRLF beforehand would fail the check on the \r\n vs \n trivia
            // mismatch. For default whitespace `finalized` is `formatted` unchanged.
            var finalized
                = FinalizeWhitespace(
                    formatted,
                    whitespace);

            return await FinishAsync(
                captureText,
                checkOnly,
                finalized,
                sourceFile.InputEncoding,
                originalText,
                path,
                warnings,
                whitespace,
                cancellationToken);
        }
        catch (NotImplementedException ex)
        {
            return new FormatResult(
                path,
                FormatStatus.Errored,
                $"unsupported syntax: {ex
                    .Message}");
        }
        catch (Exception ex)
        {
            return new FormatResult(
                path,
                FormatStatus.Errored,
                ex.Message);
        }
    }

    private static List<Diagnostic> ParseErrors(
        SyntaxTree syntaxTree,
        CancellationToken cancellationToken)
        => syntaxTree
            .GetDiagnostics(
                cancellationToken)
            .Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

    /// <summary>
    /// Builds the result for a file whose default-configuration parse failed. csf parses a
    /// single preprocessor configuration (no symbols defined); a construct whose closing
    /// delimiter lives inside an <c>#if</c>/<c>#elif</c> branch — e.g. <c>Foo(a, b</c> ⏎
    /// <c>#if DEBUG</c> ⏎ <c>?? c);</c> ⏎ <c>#endif</c> (issue #238) — is then unbalanced and
    /// will not parse, even though it compiles cleanly under any real build config. Rather
    /// than ERROR (which the round-trip guard would also do on the output), leave the file
    /// UNCHANGED and report a non-fatal advisory: csf cannot reformat branch-dependent
    /// syntax under symbol-agnostic parsing, but it must never corrupt it.
    /// </summary>
    private static FormatResult ParseErrorResult(
        List<Diagnostic> parseErrors,
        string path,
        SyntaxTree syntaxTree)
    {
        if (BranchDependentSyntaxExplainsParseErrors(syntaxTree))
        {
            return new FormatResult(
                path,
                FormatStatus.NoChange,
                Warnings: [
                    """left unchanged: a construct's closing delimiter is inside an #if/#elif branch; csf parses one configuration and cannot safely reformat branch-dependent syntax""",
                ]);
        }

        return new FormatResult(
            path,
            FormatStatus.Errored,
            $"parse error: {parseErrors[0]}");
    }

    /// <summary>
    /// True when the default-configuration parse errors disappear once one of the file's own
    /// conditional-directive symbols is defined — proof that the failure is branch-dependent
    /// syntax (a real configuration parses cleanly), not a genuine syntax error. Collects the
    /// identifiers named in every <c>#if</c>/<c>#elif</c> condition and re-parses with each
    /// one defined; a clean parse under any of them confirms the file is well-formed under a
    /// real build config.
    /// </summary>
    private static bool BranchDependentSyntaxExplainsParseErrors(
        SyntaxTree syntaxTree)
    {
        var conditionalSymbols
            = ConditionalDirectiveSymbols(
                syntaxTree);

        if (conditionalSymbols.Count == 0)
        {
            return false;
        }

        var sourceText
            = syntaxTree
                .ToString();

        return conditionalSymbols
            .Any(symbol => ParsesCleanlyWith(sourceText, symbol));
    }

    private static HashSet<string> ConditionalDirectiveSymbols(
        SyntaxTree syntaxTree)
    {
        HashSet<string> symbols
            = new(
                StringComparer.Ordinal);

        foreach (var trivia in syntaxTree
                .GetRoot()
                .DescendantTrivia())
        {
            CollectConditionDirectiveSymbols(
                symbols,
                trivia);
        }

        return symbols;
    }

    private static void CollectConditionDirectiveSymbols(
        HashSet<string> symbols,
        SyntaxTrivia trivia)
    {
        if (trivia
                .GetStructure() is not ConditionalDirectiveTriviaSyntax conditionalDirective)
        {
            return;
        }

        foreach (var identifierName in conditionalDirective
                .Condition
                .DescendantNodesAndSelf()
                .OfType<IdentifierNameSyntax>())
        {
            symbols
                .Add(
                    identifierName
                        .Identifier
                        .Text);
        }
    }

    private static bool ParsesCleanlyWith(
        string sourceText,
        string symbol)
    {
        var cSharpParseOptions
            = new CSharpParseOptions()
                .WithPreprocessorSymbols(
                    symbol);

        return !CSharpSyntaxTree
            .ParseText(
                sourceText,
                cSharpParseOptions)
            .GetDiagnostics()
            .Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>
    /// True when the file parses to an empty compilation unit (no members, no
    /// usings) while its source carries disabled text — the whole-file
    /// <c>#if SYMBOL</c> wrap. Such a file has NOTHING in the active
    /// configuration for the formatter to see.
    /// </summary>
    private static bool IsEntirelyInactiveFile(
        SyntaxTree syntaxTree)
        => syntaxTree
            .GetRoot() is CompilationUnitSyntax
        {
            Members.Count: 0,
            Usings.Count: 0,
            AttributeLists.Count: 0
        } root
            && root
                .DescendantTrivia(
                    descendIntoTrivia: true)
                .Any(trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia));

    /// <summary>
    /// Resolves what every pass of the per-file transform reads besides its text (see
    /// <see cref="PassInputs"/>). All of it is per-project or per-file — keyed on the file's
    /// path within the workspace and on <paramref name="useWorkspace"/>, not on the iterated
    /// text — so it is computed once, before the fixpoint loop, and stays constant across
    /// passes and preprocessor configurations.
    /// </summary>
    private PassInputs ResolvePassInputs(
        IReadOnlyList<IReadOnlyList<string>> branchConfigurations,
        CsfOptions csfOptions,
        CSharpParseOptions? defaultParseOptions,
        string path,
        string? presuppliedSource,
        bool semanticModelNeeded,
        SyntaxTree syntaxTree,
        bool useWorkspace,
        CancellationToken cancellationToken)
    {
        // Multi-TFM removal safety: the file's model in the project's OTHER TFM
        // compilations, so a removal rule can intersect its decision across every TFM (e.g.
        // RedundantNullForgiving strips a `!` only when redundant under ALL of them — the
        // MoreLINQ fix). AllModelsForTree element 0 is exactly the primary model; the rule
        // pipeline re-prepends the per-pass-rebound primary, so we thread only the EXTRAS
        // here. Empty for a single-TFM project or single-file mode (no workspace) →
        // byte-identical there. Read in Csf.Cli — Csf.Layout cannot see SemanticModelProvider
        // — and threaded down, the same way the language-version gates and
        // workspaceIsFullySound are. Keyed on the file's PATH within the workspace (not the
        // iterated text), so it is computed once before the loop; the rules rebind each extra
        // model onto the current pass's node tree per query (SemanticModelRebind.OntoNodeTree).
        var extraTfmModels
            = ExtraTfmModelsFor(
                semanticModelNeeded,
                syntaxTree,
                useWorkspace);

        // Multi-TFM removal-safety FLOOR: true when the file's project has any TFM
        // csf compiled against APPROXIMATE host-fallback references (net11's annotated TPA
        // standing in for a netstandard*/net4x facade). The per-TFM models then carry net11's
        // nullable annotations — a lie — so the nullable-sensitive removal rules cannot prove a
        // `!` redundant under the unmodelable TFM and must KEEP it (the MoreLINQ fix). Read here
        // in Csf.Cli (Csf.Layout cannot see SemanticModelProvider) and threaded down as a single
        // bool, the same way the version gates / workspaceIsFullySound are. False in single-file
        // mode (no workspace) and for an all-net{N} project → those paths stay byte-identical.
        // Keyed on the project, not the text → computed once before the loop.
        var projectHasApproximateTfmReferences
            = ProjectHasApproximateTfmReferencesFor(
                semanticModelNeeded,
                syntaxTree,
                useWorkspace);

        // Which version-gated syntax upgrades the file's project allows (LanguageGatesFor).
        // Per-project → computed once before the loop.
        var languageGates
            = LanguageGatesFor(
                path,
                useWorkspace);

        // unused_private_member short-circuit (perf): a file ABSENT from the workspace's
        // precomputed dead-candidate set holds no removal candidate, so the rule can skip its
        // whole-compilation reachability/diagnostic work — the two signals were computed ONCE in
        // the pre-pass (ProjectDeadCandidateAnalysis) over the stable project compilations rather
        // than re-derived from a fresh per-file compilation, which is what made the rule O(files²).
        // A NULL set means the optimization is OFF (single-file mode, a non-sound workspace, or no
        // pre-pass) → true, so the rule keeps its full per-file path, byte-identical to before.
        // Path-keyed the SAME way the workspace binding is (raw FilePath, Ordinal), so a file that
        // gets workspace binding is matched consistently; a path that misses the set also misses
        // workspace binding, where the rule's soundness floor no-ops it anyway. Keyed on the file's
        // path, not the iterated text → computed once before the loop. Read here in Csf.Cli
        // (Csf.Layout cannot see SemanticModelProvider) and threaded down like workspaceIsFullySound.
        var fileHasDeadMemberCandidates
            = SemanticModelProvider.CurrentWorkspaceDeadCandidateFiles is not { } deadCandidateFiles
                || deadCandidateFiles
                    .Contains(
                        path);

        return new PassInputs(
            BranchConfigurations: branchConfigurations,
            CancellationToken: cancellationToken,
            CsfOptions: csfOptions,
            DefaultParseOptions: defaultParseOptions,
            ExtraTfmModels: extraTfmModels,
            FileHasDeadMemberCandidates: fileHasDeadMemberCandidates,
            LanguageGates: languageGates,
            MemberReorderAllowed: _isMemberReorderEnabled,
            Path: path,
            PresuppliedSource: presuppliedSource,
            ProjectHasApproximateTfmReferences: projectHasApproximateTfmReferences,
            SemanticModelNeeded: semanticModelNeeded);
    }

    /// <summary>
    /// The file's models in the project's OTHER TFM compilations (multi-TFM removal
    /// safety) — <see cref="SemanticModelProvider.AllModelsForTree"/> element 0 is the primary
    /// model the rule pipeline re-binds per pass, so only the extras (elements 1..N) are threaded.
    /// Empty when no semantic work is needed, in single-file mode (no workspace), or for a
    /// single-TFM project — keeping those paths byte-identical.
    /// </summary>
    private static List<SemanticModel> ExtraTfmModelsFor(
        bool semanticModelNeeded,
        SyntaxTree syntaxTree,
        bool useWorkspace)
    {
        if (!semanticModelNeeded
            || !useWorkspace)
        {
            return [];
        }

        return SemanticModelProvider
            .AllModelsForTree(
                syntaxTree)
            .Skip(
                1)
            .ToList();
    }

    /// <summary>
    /// Whether the file's project has any TFM csf compiled against APPROXIMATE host-fallback
    /// references (the multi-TFM removal-safety FLOOR) — when <c>true</c> the nullable-
    /// sensitive removal rules cannot prove a node redundant under the unmodelable TFM and keep it.
    /// <c>false</c> when no semantic work is needed, in single-file mode (no workspace), or for an
    /// all-<c>net{N}</c> project — keeping those paths byte-identical.
    /// </summary>
    private static bool ProjectHasApproximateTfmReferencesFor(
        bool semanticModelNeeded,
        SyntaxTree syntaxTree,
        bool useWorkspace)
    {
        if (!semanticModelNeeded
            || !useWorkspace)
        {
            return false;
        }

        return SemanticModelProvider
            .ProjectHasApproximateTfmReferences(
                syntaxTree);
    }

    /// <summary>
    /// Which version-gated syntax upgrades the file's project allows. They must respect the
    /// project's effective C# version, or the output fails to compile under the real
    /// language version (file-scoped namespaces need C# 10 → CS8370; raw string literals
    /// need C# 11 → CS8936/CS8967). A multi-targeting library that also targets
    /// netstandard2.0 / net4xx compiles every file under the LOWEST version. Single-file
    /// mode (no workspace) allows every feature, so csf keeps its default behaviour there.
    /// </summary>
    private static LanguageGates LanguageGatesFor(
        string path,
        bool useWorkspace)
    {
        bool Allows(
            LanguageFeature feature)
            => !useWorkspace
                || SemanticModelProvider
                    .Allows(
                        feature,
                        path);

        return new LanguageGates(
            FileScopedNamespaces: Allows(
                LanguageFeature.FileScopedNamespaces),
            NewlinesInInterpolations: Allows(
                LanguageFeature.NewlinesInInterpolations),
            NotPattern: Allows(
                LanguageFeature.NotPattern),
            RawStringLiterals: Allows(
                LanguageFeature.RawStringLiterals),
            SwitchExpression: Allows(
                LanguageFeature.SwitchExpression),
            TargetTypedDefault: Allows(
                LanguageFeature.TargetTypedDefault),
            TargetTypedNew: Allows(
                LanguageFeature.TargetTypedNew));
    }

    /// <summary>
    /// Spec § 14: every <c>#if</c> / <c>#elif</c> / <c>#else</c> branch is formatted. After
    /// the default configuration csf formats the text once per symbol set that turns on a
    /// branch still off (<see cref="PassInputs.BranchConfigurations"/>), then the default
    /// configuration again, and repeats until a whole round changes nothing: the output is
    /// then a fixed point of every configuration, so a second run leaves it alone. A set
    /// under which the text does not parse, or whose pass fails the round-trip check, leaves
    /// its branches as written, with a warning; a file whose rounds never settle keeps the
    /// default configuration's output.
    /// </summary>
    private static (string Formatted, IReadOnlyList<string> Warnings) WithEveryBranchFormatted(
        bool checkDefault,
        string defaultFormatted,
        IReadOnlyList<string> defaultWarnings,
        in PassInputs inputs)
    {
        if (inputs.BranchConfigurations.Count == 0)
        {
            return (
                defaultFormatted,
                defaultWarnings);
        }

        var current
            = defaultFormatted;

        List<string> skipped
            = new();

        for (
            var round = 1;
            round <= MaxBranchRounds;
            round++)
        {
            var roundStart
                = NormalizeNewlines(
                    current);

            skipped
                .Clear();

            foreach (var symbols in inputs
                    .BranchConfigurations)
            {
                // At Roslyn's newest version: a branch pass binds nothing, and a branch
                // can hold code only a newer target compiles.
                var parseOptions
                    = CSharpParseOptions
                        .Default
                        .WithPreprocessorSymbols(
                            symbols);

                var shown
                    = string
                        .Join(
                            ", ",
                            symbols);

                if (CSharpSyntaxTree
                    .ParseText(
                        current,
                        cancellationToken: inputs.CancellationToken,
                        options: parseOptions)
                    .GetDiagnostics(
                        inputs.CancellationToken)
                    .Any(
                        diagnostic =>
                            diagnostic
                                .Severity
                                == Microsoft
                                    .CodeAnalysis
                                    .DiagnosticSeverity
                                    .Error))
                {
                    skipped
                        .Add(
                            $"left the #if branches on under {shown} as written: the file does not parse with those symbols defined");

                    continue;
                }

                var branchPass
                    = RunToFixedPoint(
                        branchPass: true,
                        inputs: inputs,
                        parseOptions: parseOptions,
                        runTodoAuthor: false,
                        startText: current);

                if (branchPass
                        .RoundTripFailed
                    || !branchPass
                        .ReachedFixedPoint)
                {
                    skipped
                        .Add(
                            branchPass
                                .RoundTripFailed
                                ? $"left the #if branches on under {shown} as written: round-trip check failed ({branchPass.Reason})"
                                : $"left the #if branches on under {shown} as written: formatting them did not reach a fixed point");

                    continue;
                }

                current
                    = branchPass
                        .Formatted;
            }

            if (checkDefault)
            {
                var check
                    = RunToFixedPoint(
                        branchPass: false,
                        inputs: inputs,
                        parseOptions: inputs.DefaultParseOptions,
                        runTodoAuthor: false,
                        startText: current);

                if (check
                        .RoundTripFailed
                    || !check
                        .ReachedFixedPoint)
                {
                    break;
                }

                current
                    = check
                        .Formatted;
            }

            if (NormalizeNewlines(current) == roundStart)
            {
                return (
                    current,
                    [
                        ..defaultWarnings,
                        ..skipped
                    ]);
            }
        }

        return (
            defaultFormatted,
            [
                ..defaultWarnings,
                """left the #if branches that are off with no symbols defined as written: formatting them did not settle"""
            ]);
    }

    /// <summary>
    /// Formats <paramref name="startText"/> in ONE preprocessor configuration until the
    /// output is byte-stable (#251). Each pass is gated against ITS OWN rewritten tree before
    /// its output is adopted: the first failure stops the loop and hands the failing pass's
    /// output/tree back (iterating further is what would launder the failure). The default
    /// configuration (<paramref name="parseOptions"/> null: no symbols defined) runs every
    /// rule; a branch pass (spec § 14) lays out and applies the in-place rules only.
    /// </summary>
    private static FixedPoint RunToFixedPoint(
        bool branchPass,
        in PassInputs inputs,
        CSharpParseOptions? parseOptions,
        bool runTodoAuthor,
        string startText)
    {
        var passText
            = startText;

        FixedPoint lastPass
            = new(
                Formatted: startText,
                ReachedFixedPoint: false,
                Reason: null,
                RewrittenRoot: null!,
                RoundTripFailed: false,
                Warnings: []);

        for (
            var pass = 1;
            pass <= MaxFixpointPasses;
            pass++)
        {
            // Which concatenations the pass merged, and those it must not: exclusions
            // last one pass, so a pass is a function of its input text alone and a
            // re-format of csf's own output settles on the first pass.
            ConcatMergeLedger concatMergeLedger
                = new();

            // A merged string must fit on its line (spec § 12): a merge that came out
            // past the limit is excluded and the pass formatted again, so that
            // concatenation stays and breaks before its `+`. Each round excludes at
            // least one more of the input's finitely many chains, so this ends.
            string passFormatted;

            CompilationUnitSyntax passRewrittenRoot;

            IReadOnlyList<string> passWarnings;

            do
            {
                (
                    passFormatted,
                    passRewrittenRoot,
                    passWarnings)
                    = FormatOnce(
                        branchPass: branchPass,
                        concatMergeLedger: concatMergeLedger,
                        inputs: inputs,
                        parseOptions: parseOptions,
                        runTodoAuthor: runTodoAuthor && pass == 1,
                        text: passText);
            }
            while (concatMergeLedger
                .ExcludeMergesPastTheLimit(
                    passFormatted,
                    SpecConstants.MaxLineLength));

            var tsRoundTrip
                = PerfTimers.Now();

            var roundTripSafe
                = RoundTripCheck
                    .IsSafe(
                        out var passReason,
                        passFormatted,
                        passRewrittenRoot.SyntaxTree,
                        parseOptions);

            PerfTimers
                .Add(
                    PerfPhase.RoundTrip,
                    tsRoundTrip);

            if (!roundTripSafe)
            {
                return new FixedPoint(
                    Formatted: passFormatted,
                    ReachedFixedPoint: false,
                    Reason: passReason,
                    RewrittenRoot: passRewrittenRoot,
                    RoundTripFailed: true,
                    Warnings: passWarnings);
            }

            // Convergence is newline-INSENSITIVE: `passFormatted` is always LF (the
            // renderer's output, normalized in FormatOnce) while `passText` may still
            // be the raw CRLF seed on pass 1. An already-conformant CRLF file thus
            // reaches its fixed point in ONE pass — the early-exit / --check hot path
            // is unchanged — without the seed having to be pre-normalized (which would
            // disarm the round-trip net above). From pass 2 on, `passText` is itself
            // LF, so this is a plain equality.
            // A string already in `+` pieces whose piece runs past the limit at the
            // indent csf gave it is re-cut to fit (spec § 12). It runs on the checked
            // render, as only rendered text tells a piece's column; the next pass lays
            // the new pieces out and checks them, and the run's value is kept.
            if (inputs.CsfOptions.RuleEnabled(StringPieceRecut.RuleId))
            {
                passFormatted
                    = StringPieceRecut
                        .Apply(
                            SpecConstants.MaxLineLength,
                            parseOptions,
                            passFormatted);
            }

            var reached
                = passFormatted == NormalizeNewlines(passText);

            lastPass
                = new FixedPoint(
                    Formatted: passFormatted,
                    ReachedFixedPoint: reached,
                    Reason: null,
                    RewrittenRoot: passRewrittenRoot,
                    RoundTripFailed: false,
                    Warnings: passWarnings);

            if (reached)
            {
                break;
            }

            passText
                = passFormatted;
        }

        return lastPass;
    }

    /// <summary>
    /// The whole per-file transform for ONE pass: parse the current text → author-tag TODOs
    /// (first pass only) → bind a primary SemanticModel to THIS tree → Rewrite → Build →
    /// Render → normalize newlines. Reads the per-project inputs resolved before the loop
    /// from <paramref name="inputs"/>; returns the rendered (LF) text, the rewritten tree the
    /// round-trip check runs against, and that pass's warnings. The fixpoint loop
    /// (<see cref="RunToFixedPoint"/>) calls it until the output is byte-stable (#251).
    /// </summary>
    private static (string Formatted, CompilationUnitSyntax RewrittenRoot, IReadOnlyList<string> Warnings) FormatOnce(
        bool branchPass,
        ConcatMergeLedger concatMergeLedger,
        in PassInputs inputs,
        CSharpParseOptions? parseOptions,
        bool runTodoAuthor,
        string text)
    {
        var tsParse
            = PerfTimers.Now();

        var passTree
            = CSharpSyntaxTree
                .ParseText(
                    text,
                    cancellationToken: inputs.CancellationToken,
                    options: parseOptions,
                    path: inputs.Path);

        PerfTimers
            .Add(
                PerfPhase.Parse,
                tsParse);

        var passRoot
            = (CompilationUnitSyntax)passTree
                .GetRoot(
                    inputs.CancellationToken);

        // Author-tag TODO-family markers (spec § 12) — only on the FIRST pass,
        // on the freshly parsed original tree, so each comment's line number still
        // matches the file git blame indexed. Re-tagging on a later pass would key
        // off the reformatted (line-shifted) text, so it is skipped: an already-
        // tagged marker is a no-op anyway, and a marker with no known handle stays
        // untagged either way. Skipped when the input did not come straight from
        // disk (presupplied line numbers may not match the blamed file) or when
        // there is no marker (the blame gate).
        if (runTodoAuthor
            && inputs.PresuppliedSource is null
            && TodoAuthorRewriter
                .ContainsMarker(
                    text))
        {
            var blame
                = GitBlameProvider
                    .Blame(
                        inputs.Path);

            if (blame is not null)
            {
                // Back into a tree with the pass tree's options and path: the root the
                // rewriter returns has a tree of its own with neither, and the workspace
                // finds the file's compilation by path.
                passRoot
                    = TreeOrigin
                        .Restore(
                            passTree,
                            (CompilationUnitSyntax)new TodoAuthorRewriter(
                                blame)
                                .Visit(
                                    passRoot));

                passTree
                    = passRoot
                        .SyntaxTree;
            }
        }

        // Fresh primary model bound to THIS pass's tree (#251 correctness #1): the
        // model MUST match the tree being rewritten, so it is re-bound every pass —
        // a stale model from an earlier pass throws / silently degrades.
        var tsBindPrimary
            = PerfTimers.Now();

        // A branch pass binds nothing: the semantic rules follow the default
        // configuration alone (spec § 14).
        var passModel
            = inputs
                .SemanticModelNeeded
                && !branchPass
                ? SemanticModelProvider
                    .ForSingleTree(
                        passTree)
                : null;

        PerfTimers
            .Add(
                PerfPhase.BindPrimary,
                tsBindPrimary);

        var tsRewrite
            = PerfTimers.Now();

        var passRewrittenRoot
            = CSharpDocBuilder
                .Rewrite(
                    codeMovesAllowed: !branchPass,
                    compilationUnit: passRoot,
                    concatMergeLedger: concatMergeLedger,
                    disabledRuleIds: inputs
                        .CsfOptions
                        .DisabledRuleIds,
                    extraTfmModels: inputs.ExtraTfmModels,
                    fileHasDeadMemberCandidates: inputs.FileHasDeadMemberCandidates,
                    fileScopedNamespacesAllowed: inputs
                        .LanguageGates
                        .FileScopedNamespaces,
                    finalModel: out var passRewriteFinalModel,
                    memberReorderAllowed: inputs.MemberReorderAllowed,
                    model: passModel,
                    notPatternAllowed: inputs
                        .LanguageGates
                        .NotPattern,
                    projectHasApproximateTfmReferences: inputs.ProjectHasApproximateTfmReferences,
                    rawStringLiteralsAllowed: inputs
                        .LanguageGates
                        .RawStringLiterals,
                    sortSystemDirectivesFirst: inputs
                        .CsfOptions
                        .SortSystemDirectivesFirst,
                    // The string values of every compilation of the run: unused_private_member
                    // keeps a private member another project names by reflection. Asked for
                    // only when that rule weighs a removal; memoized per workspace model.
                    stringValuesOfTheRun: () =>
                        SemanticModelProvider.CurrentWorkspaceStringValues,
                    switchExpressionAllowed: inputs
                        .LanguageGates
                        .SwitchExpression,
                    targetTypedDefaultAllowed: inputs
                        .LanguageGates
                        .TargetTypedDefault,
                    targetTypedNewAllowed: inputs
                        .LanguageGates
                        .TargetTypedNew,
                    warnings: out var passWarnings,
                    // The unused_private_member rule removes code on PROVEN non-usage, so it
                    // fires only on a fully-sound workspace; a Degraded/Failed workspace (or
                    // single-file mode, where this reads false) skips removal. Read here in
                    // Csf.Cli — Csf.Layout cannot see SemanticModelProvider — and threaded
                    // down, the same way the language-version gate flags are.
                    workspaceIsFullySound: SemanticModelProvider.CurrentWorkspaceIsFullySound);

        // The chain-chop layer (spec § 4) classifies each member-access link's
        // receiver as a type vs a value via a SemanticModel. The pre-format rewrites
        // produce a fresh tree, so the rewrite-time model no longer maps to the
        // rewritten nodes — we need a model bound to the REWRITTEN tree for the render.
        //
        // Fast-path: reuse the model returned by Rewrite when its SyntaxTree
        // reference-equals passRewrittenRoot.SyntaxTree. This happens whenever the
        // syntactic pipeline (last step of Rewrite) was a no-op — the rewritten
        // tree is unchanged, so the final semantic model is still valid for the
        // render phase. The reference check is the sound guard: GetSymbolInfo
        // rejects nodes from a different tree (silently degrading chain-chop), so
        // reuse is only safe when the trees are identical.
        PerfTimers
            .Add(
                PerfPhase.Rewrite,
                tsRewrite);

        var tsBindRender
            = PerfTimers.Now();

        var passRenderModel
            = RenderModelFor(
                rewriteFinalModel: passRewriteFinalModel,
                rewrittenRoot: passRewrittenRoot);

        PerfTimers
            .Add(
                PerfPhase.BindRender,
                tsBindRender);

        var tsBuild
            = PerfTimers.Now();

        var passDoc
            = CSharpDocBuilder
                .Build(
                    passRewrittenRoot,
                    passRenderModel,
                    inputs
                        .LanguageGates
                        .NewlinesInInterpolations,
                    separateImportDirectiveGroups: inputs
                        .CsfOptions
                        .SeparateImportDirectiveGroups,
                    indentUnit: IndentUnitOf(
                        inputs.CsfOptions));

        PerfTimers
            .Add(
                PerfPhase.Build,
                tsBuild);

        // Per-file renderer carrying this file's resolved indent. Default whitespace
        // (Space/4) yields `new DocRenderer(IndentStyle.Space, 4)` — identical to the
        // old shared `new DocRenderer()` — so the unconfigured path stays byte-identical.
        DocRenderer passDocRenderer
            = new(
                indentStyle: inputs
                    .CsfOptions
                    .Whitespace
                    .IndentStyle,
                indentWidth: inputs
                    .CsfOptions
                    .Whitespace
                    .IndentSize);

        // Roslyn's NormalizeWhitespace() — spliced in by several visitors to render
        // a node's header/expression — defaults to \r\n regardless of OS, while the
        // Doc renderer emits \n. That mix leaks CRLF into otherwise-LF output, so the
        // --check comparison (byte-exact) sees a difference the writer would erase
        // (SourceFileWriter normalizes newlines on write) — a phantom non-idempotency.
        // Normalize here so the comparison matches what gets written.
        var tsRender
            = PerfTimers.Now();

        var passFormatted
            = NormalizeNewlines(
                passDocRenderer
                    .Render(
                        passDoc));

        PerfTimers
            .Add(
                PerfPhase.Render,
                tsRender);

        return (
            passFormatted,
            passRewrittenRoot,
            passWarnings);
    }

    /// <summary>
    /// Returns the <see cref="SemanticModel"/> to use for the render phase (chain-chop
    /// receiver classification). Reuses <paramref name="rewriteFinalModel"/> from the
    /// rewrite phase when its <see cref="SemanticModel.SyntaxTree"/> reference-equals
    /// <c>rewrittenRoot.SyntaxTree</c> — i.e. the syntactic pipeline was a no-op and
    /// produced no new tree. Falls back to a fresh <see cref="SemanticModelProvider.ForSingleTree"/>
    /// bind whenever the trees differ; <c>ForSingleTree</c> returns the workspace's
    /// per-file compilation when one is published and the BCL-only fallback otherwise
    /// (#205 design § 2.2).
    /// </summary>
    /// <remarks>
    /// The reference check is the sound guard: <c>GetSymbolInfo</c> rejects nodes from
    /// a different tree (silently degrading chain-chop), so reuse is only safe when the
    /// trees are identical.
    /// </remarks>
    private static SemanticModel? RenderModelFor(
        SemanticModel? rewriteFinalModel,
        CompilationUnitSyntax rewrittenRoot)
    {
        // No useWorkspace gate: SemanticModelProvider.ForSingleTree handles the
        // no-workspace case by returning the BCL-only fallback compilation. The
        // render-phase chain-chop layer's ReceiverClassifier degrades gracefully
        // when the model returns no symbol info for a node, falling back to the
        // identifier-casing heuristic per receiver (see ChainChop.cs xmldoc).
        // Always returning the best model we can produce is sound and consistent
        // with the rewrite phase (#205 design § 2.2).
        if (rewriteFinalModel is not null
            && ReferenceEquals(
                rewriteFinalModel.SyntaxTree,
                rewrittenRoot.SyntaxTree))
        {
            return rewriteFinalModel;
        }

        return SemanticModelProvider
            .ForSingleTree(
                rewrittenRoot.SyntaxTree);
    }

    // One indentation level as text for the layout's literal chain-link prefixes: the
    // file's indent_style and indent_size, as the renderer's.
    private static string IndentUnitOf(
        CsfOptions csfOptions)
        => csfOptions.Whitespace.IndentStyle == IndentStyle.Tab
            ? "\t"
            : new string(
                ' ',
                csfOptions
                    .Whitespace
                    .IndentSize);

    // Collapse \r\n and bare \r to \n, matching SourceFileWriter's write-time
    // normalization. Keeps the in-memory comparison consistent with what is written.
    private static string NormalizeNewlines(
        string text)
        => text
            .Replace(
                "\r\n",
                "\n")
            .Replace(
                "\r",
                "\n");

    /// <summary>
    /// When the diagnostic flag <c>CSF_DEBUG_DUMP_BROKEN=1</c> is set, writes four
    /// artifacts next to the source file so a round-trip-check failure can be
    /// triaged offline:
    /// <list type="bullet">
    ///   <item><c>{path}.csf-broken</c> — the renderer's raw output.</item>
    ///   <item><c>{path}.csf-rewritten</c> — the rewriter's pre-render tree as canonical text.</item>
    ///   <item><c>{path}.csf-broken.norm</c> — broken's reparse, NormalizeWhitespace'd
    ///       (matches one side of the structural compare).</item>
    ///   <item><c>{path}.csf-rewritten.norm</c> — rewritten's NormalizeWhitespace'd form
    ///       (matches the other side).</item>
    /// </list>
    /// A <c>diff</c> of the two <c>.norm</c> files isolates the structural
    /// difference that failed the round-trip. Default-off — opt-in only.
    /// </summary>
    private static void MaybeDumpRoundTripFailureArtifacts(
        string formatted,
        string path,
        CompilationUnitSyntax rewrittenRoot)
    {
        if (Environment.GetEnvironmentVariable("CSF_DEBUG_DUMP_BROKEN") != "1")
        {
            return;
        }

        File
            .WriteAllText(
                $"{path}.csf-broken",
                formatted);

        File
            .WriteAllText(
                $"{path}.csf-rewritten",
                rewrittenRoot.ToFullString());

        File
            .WriteAllText(
                $"{path}.csf-broken.norm",
                CSharpSyntaxTree
                    .ParseText(
                        formatted)
                    .GetRoot()
                    .NormalizeWhitespace()
                    .ToFullString());

        File
            .WriteAllText(
                $"{path}.csf-rewritten.norm",
                rewrittenRoot
                    .NormalizeWhitespace()
                    .ToFullString());
    }

    /// <summary>
    /// Applies a file's resolved <see cref="WhitespaceOptions"/> to the LF-normalized
    /// renderer output, returning the byte-exact final text. Pure: LF text in, final
    /// text out. Default whitespace (<see cref="LineEnding.Lf"/> + final newline) returns
    /// the input UNCHANGED, so the unconfigured path is provably byte-identical to today.
    /// </summary>
    /// <remarks>
    /// Order matters: strip/keep the trailing newline on the LF text FIRST, then expand
    /// to CRLF — so a CRLF run never double-handles a <c>\r</c>. The renderer already ends
    /// the file with exactly one <c>\n</c>, so the final-newline keep-case is a no-op and
    /// the strip-case removes every trailing newline char.
    /// </remarks>
    private static string FinalizeWhitespace(
        string lfText,
        WhitespaceOptions whitespace)
    {
        if (UsesDefaultSerialization(whitespace))
        {
            return lfText;
        }

        var withFinalNewline
            = whitespace
                .InsertFinalNewline
                ? lfText
                : lfText
                    .TrimEnd(
                        '\n');

        return whitespace.LineEnding == LineEnding.Crlf
            ? withFinalNewline
                .Replace(
                    "\n",
                    "\r\n")
            : withFinalNewline;
    }

    /// <summary>
    /// Shared tail of the format paths: reports <see cref="FormatStatus.NoChange"/> or
    /// <see cref="FormatStatus.Changed"/> against the original on-disk text, writing the file
    /// unless <paramref name="checkOnly"/>. When <paramref name="captureText"/> is true the
    /// finalized text is stored in <see cref="FormatResult.FormattedText"/> (the daemon path)
    /// instead of being written.
    /// </summary>
    private static async Task<FormatResult> FinishAsync(
        bool captureText,
        bool checkOnly,
        string formatted,
        SourceEncoding inputEncoding,
        string originalText,
        string path,
        IReadOnlyList<string> warnings,
        WhitespaceOptions whitespace,
        CancellationToken cancellationToken)
    {
        if (IsAlreadyFinal(formatted, inputEncoding, originalText, whitespace))
        {
            return new FormatResult(
                path,
                FormatStatus.NoChange,
                FormattedText: captureText
                    ? formatted
                    : null,
                Warnings: warnings,
                Whitespace: whitespace);
        }

        if (!checkOnly
            && !captureText)
        {
            await WriteFinalizedAsync(
                formatted,
                path,
                whitespace,
                cancellationToken);
        }

        return new FormatResult(
            path,
            FormatStatus.Changed,
            FormattedText: captureText
                ? formatted
                : null,
            Warnings: warnings,
            Whitespace: whitespace);
    }

    // The file is already in its final form when its text equals the finalized text AND a
    // requested UTF-8 BOM is already present on disk. The text comparison alone misses a
    // BOM-only change — the BOM lives in the encoding, not the decoded text — so a
    // `charset = utf-8-bom` file whose text is otherwise unchanged would wrongly report
    // NoChange and never get its BOM. The default path (no `charset` override) keeps the
    // pure text comparison, so it stays byte-identical: csf has never re-added a BOM to a
    // BOM-less file on an otherwise-clean format, and still does not.
    private static bool IsAlreadyFinal(
        string formatted,
        SourceEncoding inputEncoding,
        string originalText,
        WhitespaceOptions whitespace)
    {
        if (formatted != originalText)
        {
            return false;
        }

        return !whitespace
            .Utf8Bom
            || inputEncoding == SourceEncoding.Utf8Bom;
    }

    private static async Task WriteFinalizedAsync(
        string finalized,
        string path,
        WhitespaceOptions whitespace,
        CancellationToken cancellationToken)
    {
        if (UsesDefaultSerialization(whitespace))
        {
            await SourceFileWriter
                .WriteAsync(
                    path,
                    finalized,
                    cancellationToken);

            return;
        }

        await SourceFileWriter
            .WriteFinalizedAsync(
                finalized,
                path,
                whitespace.Utf8Bom,
                cancellationToken);
    }

    // True when a file wants csf's existing serialization — LF, a final newline, and the
    // canonical (non-overridden) encoding. Such files take the unchanged WriteAsync path,
    // keeping the default write byte-identical to today; any override routes to
    // WriteFinalizedAsync, which writes the finalized text verbatim.
    private static bool UsesDefaultSerialization(
        WhitespaceOptions whitespace)
        => whitespace
            .InsertFinalNewline
            && whitespace.LineEnding == LineEnding.Lf
            && !whitespace
                .Utf8Bom;

    /// <summary>
    /// What formatting a text to its fixed point in one preprocessor configuration gave:
    /// the last pass's output, rewritten tree and warnings; whether the output stopped
    /// changing; and, when a pass failed the round-trip check, that the loop stopped there
    /// and why.
    /// </summary>
    private readonly record struct FixedPoint(
        string Formatted,
        string? Reason,
        bool ReachedFixedPoint,
        CompilationUnitSyntax RewrittenRoot,
        bool RoundTripFailed,
        IReadOnlyList<string> Warnings);

    /// <summary>
    /// The version-gated syntax upgrades the file's project's effective C# version allows
    /// (see <see cref="LanguageGatesFor"/>); every gate is true in single-file mode.
    /// </summary>
    private readonly record struct LanguageGates(
        bool FileScopedNamespaces,
        bool NewlinesInInterpolations,
        bool NotPattern,
        bool RawStringLiterals,
        bool SwitchExpression,
        bool TargetTypedDefault,
        bool TargetTypedNew);

    /// <summary>
    /// What every pass of the per-file transform reads besides its text: the per-project and
    /// per-file inputs <see cref="ResolvePassInputs"/> computes once before the fixpoint loop.
    /// Passed by <c>in</c> to the pass methods in place of the locals they used to close over.
    /// </summary>
    private readonly record struct PassInputs(
        IReadOnlyList<IReadOnlyList<string>> BranchConfigurations,
        CsfOptions CsfOptions,
        CSharpParseOptions? DefaultParseOptions,
        List<SemanticModel> ExtraTfmModels,
        bool FileHasDeadMemberCandidates,
        LanguageGates LanguageGates,
        bool MemberReorderAllowed,
        string Path,
        string? PresuppliedSource,
        bool ProjectHasApproximateTfmReferences,
        bool SemanticModelNeeded,
        CancellationToken CancellationToken);
}
