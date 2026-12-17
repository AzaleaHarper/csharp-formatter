using Csf.Domain;
using Csf.Io;
using Csf.Layout;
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
/// Outcome of formatting one file. <see cref="Warnings"/> is what the run says about the
/// file without failing it (a file left as written, a branch not formatted).
/// <see cref="FormattedText"/> is the final text when the caller asked for it
/// (<c>captureText</c> in <see cref="FormatRunner.FormatAsync"/>): a run over standard
/// input writes it to standard output in place of the file.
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
    // Rounds of branch passes (spec § 14) before csf gives up on a file's #if branches
    // settling and keeps the default configuration's output.
    private const int MaxBranchRounds
        = 3;

    // A conformant file settles in one pass, most others in two (a syntactic rewrite that
    // enables a semantic rule); the cap stops a file that oscillates, which keeps its last
    // output and gets a warning.
    private const int MaxFixpointPasses
        = 5;

    private readonly bool _isMemberReorderEnabled;

    private readonly CsfConfigResolver? _resolver;

    /// <summary>
    /// <paramref name="memberReorderEnabled"/> is the run's member-reorder switch, off when
    /// any in-scope file's <c>.editorconfig</c> sets <c>csf_reorder_members = false</c>;
    /// <paramref name="resolver"/> gives each file its <see cref="CsfOptions"/>, or null for
    /// <see cref="CsfOptions.Default"/> everywhere.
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
    /// Formats one file. <paramref name="presuppliedSource"/> is the text the whole-set
    /// pre-pass produced for it, parsed in place of the file; the result is still compared
    /// to the text on disk, so <c>--check</c> reports a file the pre-pass alone would change.
    /// <paramref name="alreadyRead"/> is the file as the caller read it (the clean-file memo
    /// hashes it before deciding), formatted instead of a second read so the memo's key
    /// names the bytes formatted. <paramref name="sourceText"/> stands in for the file's
    /// text (a run over standard input): the path still chooses the project and the
    /// <c>.editorconfig</c>, the file need not exist, and change detection goes by the text
    /// alone (<see cref="IsAlreadyFinal"/>). <paramref name="captureText"/> returns the
    /// final text in <see cref="FormatResult.FormattedText"/> instead of writing it.
    /// </summary>
    public async Task<FormatResult> FormatAsync(
        bool checkOnly,
        string path,
        bool captureText = false,
        string? presuppliedSource = null,
        string? sourceText = null,
        bool useWorkspace = true,
        SourceFile? alreadyRead = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var sourceFile
                = sourceText is null
                    ? alreadyRead
                        ?? await SourceFileReader
                            .ReadAsync(
                                path,
                                cancellationToken)
                    : new SourceFile(
                        path,
                        SourceEncoding.Utf8Bom,
                        sourceText);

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
            if (FormatSkipMarker
                .IsPresent(
                    originalText))
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange);
            }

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
                    csfOptions
                        .RawKeys,
                    path,
                    originalText))
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange);
            }

            // csf keeps the file's own line endings (spec § 1): the pipeline runs on LF text
            // and the file's kind is restored when the output is finalized, so a CRLF checkout
            // formats exactly like an LF one. `end_of_line` only decides for a file with no
            // line break yet. A file mixing kinds is left alone.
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

            // The semantic model is bound only when a rule needs it: the member reorder or
            // an enabled semantic rule. Without a workspace SemanticModelProvider.ForSingleTree
            // binds against the BCL alone, which every rewriter's own safety floor allows for.
            // RuleIds is taken with every version gate open, so an empty set means every rule
            // is off whatever the language version.
            var semanticModelNeeded
                = _isMemberReorderEnabled
                    || SemanticRewriterPipeline
                        .RuleIds(
                            csfOptions
                                .DisabledRuleIds)
                        .Count
                        > 0;

            // Parsed with the file's path, so SemanticModelProvider.ForSingleTree can find the
            // workspace's compilation for it, and at the language version the file's project
            // compiles it at: Roslyn binds a tree at the tree's own version, whose default is
            // the newest, under which older code reads differently (from C# 14, `field` in an
            // accessor is the property's backing field). Null in single-file mode.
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

            // A whole-file `#if SYMBOL` wrap parses as an empty compilation unit plus disabled
            // text: the default configuration has nothing to format. The branch passes format
            // its body under a symbol set that turns it on; only a body no set can turn on is
            // left as written.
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
                    semanticModelNeeded,
                    syntaxTree,
                    useWorkspace,
                    cancellationToken);

            // The per-file transform is not idempotent in one pass: a syntactic rewrite (a
            // case body braced) can enable a semantic rule that already ran in the same pass.
            // So it runs until the rendered text is stable, and one csf run leaves a file that
            // --check accepts; a conformant file renders to itself in one pass. The seed is the
            // raw text, not LF-normalized: the per-pass round-trip check compares the LF render
            // to the pass's rewritten tree, and on a CRLF file that tree's XML-doc newline token
            // is `\r\n` where the render has `\n`, which the check must see (normalizing the
            // seed would hide it and let a broken render through). Convergence is therefore
            // compared newline-insensitively, so a conformant CRLF file still settles in one.
            var text
                = pipelineText;

            CompilationUnitSyntax compilationUnitSyntax
                = null!;

            IReadOnlyList<string> warnings
                = [];

            var reachedFixedPoint
                = false;

            // The round-trip check runs per pass, inside the loop: a pass whose output does not
            // round-trip stops it, since a later pass over that output could round-trip and
            // hide the failure.
            var roundTripFailed
                = false;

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

            if (roundTripFailed)
            {
                MaybeDumpRoundTripFailureArtifacts(
                    formatted,
                    path,
                    compilationUnitSyntax);

                var failure
                    = $"round-trip check failed: {reason}";

                // The pre-pass text is safe where the per-file pipeline's is not: the pre-pass
                // parses and round-trip-checks its own output, and declarations and call sites
                // are rewritten together. Writing it keeps the callers in other files consistent
                // with the reordered declarations. The file still counts as errored: it holds
                // the reorder but not the reformat, and a run that only warned here would exit
                // 0 and hide the failure from CI and hooks.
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

            // A file that never settled within the cap keeps its last output; the warning makes
            // the oscillation visible without failing the run.
            if (!reachedFixedPoint)
            {
                warnings =
                [
                    ..warnings,
                    $"{path}: formatter did not reach a fixed point in {MaxFixpointPasses} passes; output may differ on re-format"
                ];
            }

            // The line ending and final newline are applied only past the round-trip check,
            // which compared LF text: CRLF beforehand would fail it on the trivia mismatch.
            var finalized
                = FinalizeWhitespace(
                    formatted,
                    whitespace);

            return await FinishAsync(
                captureText,
                checkOnly,
                finalized,
                sourceFile
                    .InputEncoding,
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
                ex
                    .Message);
        }
    }

    private static List<Diagnostic> ParseErrors(
        SyntaxTree syntaxTree,
        CancellationToken cancellationToken)
        => MalformedTreeDiagnostics
            .In(
                syntaxTree,
                cancellationToken);

    /// <summary>
    /// The result for a file whose default-configuration parse failed. csf parses one
    /// preprocessor configuration (no symbols defined), so a construct whose closing
    /// delimiter sits inside an <c>#if</c> branch (<c>Foo(a, b</c> / <c>#if DEBUG</c> /
    /// <c>?? c);</c> / <c>#endif</c>) is unbalanced for it though every real build compiles
    /// it. Such a file is left unchanged with a warning rather than reported as an error:
    /// csf cannot reformat branch-dependent syntax, and must not corrupt it.
    /// </summary>
    private static FormatResult ParseErrorResult(
        List<Diagnostic> parseErrors,
        string path,
        SyntaxTree syntaxTree)
    {
        if (BranchDependentSyntaxExplainsParseErrors(
            syntaxTree))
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
    /// True when the parse errors disappear with one of the file's own <c>#if</c> symbols
    /// defined: the failure is then branch-dependent syntax, not a genuine syntax error.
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
            .Any(
                symbol => ParsesCleanlyWith(
                    sourceText,
                    symbol));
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

        return !MalformedTreeDiagnostics
            .AnyIn(
                CSharpSyntaxTree
                    .ParseText(
                        sourceText,
                        cSharpParseOptions));
    }

    /// <summary>
    /// True when the file parses to an empty compilation unit while its source carries
    /// disabled text: the whole-file <c>#if SYMBOL</c> wrap.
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
                .Any(
                    trivia => trivia
                        .IsKind(
                            SyntaxKind.DisabledTextTrivia));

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
        bool semanticModelNeeded,
        SyntaxTree syntaxTree,
        bool useWorkspace,
        CancellationToken cancellationToken)
    {
        // The file's models in the project's other target frameworks, so a removal rule can
        // require its proof under every one of them. Element 0 of AllModelsForTree is the
        // primary model, which the rule pipeline rebinds per pass, so only the extras are
        // passed; the rules rebind each onto the pass's tree per query. Read here because
        // Csf.Layout cannot see SemanticModelProvider.
        var extraTfmModels
            = ExtraTfmModelsFor(
                semanticModelNeeded,
                syntaxTree,
                useWorkspace);

        // True when any target of the file's project was compiled against approximate
        // host-fallback references (the host's annotated assemblies standing in for a
        // netstandard or net4x facade), whose nullable annotations are not the target's own:
        // the nullable-sensitive removal rules then cannot prove a node redundant and keep it.
        var projectHasApproximateTfmReferences
            = ProjectHasApproximateTfmReferencesFor(
                semanticModelNeeded,
                syntaxTree,
                useWorkspace);

        var languageGates
            = LanguageGatesFor(
                path,
                useWorkspace);

        // A file absent from the workspace's dead-candidate set holds no unused_private_member
        // candidate, so the rule skips its whole-compilation work there; the set was computed
        // once over the project compilations (ProjectDeadCandidateAnalysis), where deriving it
        // per file made the rule quadratic. A null set turns the shortcut off (single-file
        // mode, a non-sound workspace): true, and the rule takes its full path. The set is
        // keyed by raw path, as the workspace binding is, so a path that misses it misses the
        // binding too, where the rule's soundness floor stops it anyway.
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
            ProjectHasApproximateTfmReferences: projectHasApproximateTfmReferences,
            SemanticModelNeeded: semanticModelNeeded);
    }

    /// <summary>
    /// The file's models in the project's other target frameworks; empty without semantic
    /// work, without a workspace, or for a single-target project.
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
    /// Whether any target of the file's project was compiled against approximate host-fallback
    /// references; false without semantic work or a workspace.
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

                if (MalformedTreeDiagnostics
                    .AnyIn(
                        CSharpSyntaxTree
                            .ParseText(
                                current,
                                cancellationToken: inputs
                                    .CancellationToken,
                                options: parseOptions),
                        inputs
                            .CancellationToken))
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
                        parseOptions: inputs
                            .DefaultParseOptions,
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
    /// Formats <paramref name="startText"/> in one preprocessor configuration until the
    /// output is stable. Each pass is round-trip checked against its own rewritten tree
    /// before its output is adopted; the first failure stops the loop and hands that pass's
    /// output and tree back, since iterating further could hide the failure. The default
    /// configuration (<paramref name="parseOptions"/> null) runs every rule; a branch pass
    /// (spec § 14) lays out and applies the in-place rules only.
    /// </summary>
    private static FixedPoint RunToFixedPoint(
        bool branchPass,
        in PassInputs inputs,
        CSharpParseOptions? parseOptions,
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
                        passRewrittenRoot
                            .SyntaxTree,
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

            // A string already in `+` pieces whose piece runs past the limit at the
            // indent csf gave it is re-cut to fit (spec § 12). It runs on the checked
            // render, as only rendered text tells a piece's column; the next pass lays
            // the new pieces out and checks them, and the run's value is kept.
            if (inputs
                .CsfOptions
                .RuleEnabled(
                    StringPieceRecut.RuleId))
            {
                passFormatted
                    = StringPieceRecut
                        .Apply(
                            SpecConstants.MaxLineLength,
                            parseOptions,
                            passFormatted);
            }

            // Newline-insensitive: on the first pass passText may still be the raw CRLF seed.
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
    /// One pass of the per-file transform: parse the text, bind a primary model to that tree,
    /// rewrite, build the doc and render it to LF text. Returns the text, the rewritten tree
    /// the round-trip check runs against, and the pass's warnings.
    /// </summary>
    private static (string Formatted, CompilationUnitSyntax RewrittenRoot, IReadOnlyList<string> Warnings) FormatOnce(
        bool branchPass,
        ConcatMergeLedger concatMergeLedger,
        in PassInputs inputs,
        CSharpParseOptions? parseOptions,
        string text)
    {
        var tsParse
            = PerfTimers.Now();

        var passTree
            = CSharpSyntaxTree
                .ParseText(
                    text,
                    cancellationToken: inputs
                        .CancellationToken,
                    options: parseOptions,
                    path: inputs
                        .Path);

        PerfTimers
            .Add(
                PerfPhase.Parse,
                tsParse);

        var passRoot
            = (CompilationUnitSyntax)passTree
                .GetRoot(
                    inputs
                        .CancellationToken);

        // Bound to this pass's tree: a model from an earlier pass throws or silently degrades
        // on the new nodes.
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
                    extraTfmModels: inputs
                        .ExtraTfmModels,
                    fileHasDeadMemberCandidates: inputs
                        .FileHasDeadMemberCandidates,
                    fileScopedNamespacesAllowed: inputs
                        .LanguageGates
                        .FileScopedNamespaces,
                    finalModel: out var passRewriteFinalModel,
                    memberReorderAllowed: inputs
                        .MemberReorderAllowed,
                    model: passModel,
                    notPatternAllowed: inputs
                        .LanguageGates
                        .NotPattern,
                    projectHasApproximateTfmReferences: inputs
                        .ProjectHasApproximateTfmReferences,
                    rawStringLiteralsAllowed: inputs
                        .LanguageGates
                        .RawStringLiterals,
                    sortSystemDirectivesFirst: inputs
                        .CsfOptions
                        .SortSystemDirectivesFirst,
                    // The string values of every compilation of the run: unused_private_member
                    // keeps a private member another project names by reflection. Asked for
                    // only when that rule weighs a removal; memoized per workspace model.
                    stringValuesOfTheRun: () => SemanticModelProvider.CurrentWorkspaceStringValues,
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
                    // unused_private_member removes code on proven non-usage, so it fires on a
                    // fully sound workspace only (false in single-file mode). Read here because
                    // Csf.Layout cannot see SemanticModelProvider.
                    workspaceIsFullySound: SemanticModelProvider.CurrentWorkspaceIsFullySound);

        PerfTimers
            .Add(
                PerfPhase.Rewrite,
                tsRewrite);

        var tsBindRender
            = PerfTimers.Now();

        // The chain layout (spec § 4) tells a type receiver from a value one through a model
        // bound to the rewritten tree, which the rewrite-time model is not once a rewrite
        // changed it.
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
                        inputs
                            .CsfOptions));

        PerfTimers
            .Add(
                PerfPhase.Build,
                tsBuild);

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

        // Roslyn's NormalizeWhitespace, which visitors splice in, breaks lines with \r\n
        // whatever the OS, while the renderer writes \n; normalized here so the text compared
        // and checked is the text written.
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
    /// The model for the render phase: <paramref name="rewriteFinalModel"/> when its tree is
    /// the rewritten tree itself (the syntactic pipeline changed nothing), else a fresh bind,
    /// since GetSymbolInfo rejects nodes of another tree and the chain layout would silently
    /// lose its receiver classification.
    /// </summary>
    private static SemanticModel? RenderModelFor(
        SemanticModel? rewriteFinalModel,
        CompilationUnitSyntax rewrittenRoot)
    {
        // Without a workspace ForSingleTree binds against the BCL alone; where the model has
        // no symbol for a receiver, the classifier falls back to the identifier's casing.
        if (rewriteFinalModel is not null
            && ReferenceEquals(
                rewriteFinalModel
                    .SyntaxTree,
                rewrittenRoot
                    .SyntaxTree))
        {
            return rewriteFinalModel;
        }

        return SemanticModelProvider
            .ForSingleTree(
                rewrittenRoot
                    .SyntaxTree);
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

    // As SourceFileWriter normalizes on write, so the text compared is the text written.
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
    /// difference that failed the round-trip.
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
                rewrittenRoot
                    .ToFullString());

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
    /// Applies a file's resolved <see cref="WhitespaceOptions"/> to the LF renderer output;
    /// the default (LF, a final newline) returns the input as it is.
    /// </summary>
    /// <remarks>
    /// The trailing newline is settled on the LF text before the CRLF expansion, so a
    /// <c>\r</c> is never handled twice; the renderer ends the file with exactly one <c>\n</c>.
    /// </remarks>
    private static string FinalizeWhitespace(
        string lfText,
        WhitespaceOptions whitespace)
    {
        if (UsesDefaultSerialization(
            whitespace))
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
    /// Reports <see cref="FormatStatus.NoChange"/> or <see cref="FormatStatus.Changed"/>
    /// against the text on disk and writes the file, unless <paramref name="checkOnly"/> or
    /// <paramref name="captureText"/>, which puts the text in
    /// <see cref="FormatResult.FormattedText"/> instead.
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
        if (IsAlreadyFinal(
            formatted,
            inputEncoding,
            originalText,
            whitespace))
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

    // The text comparison alone misses a BOM-only change, which lives in the encoding, not
    // the decoded text: a `charset = utf-8-bom` file would report NoChange and never get its
    // mark. Without that override the text decides, as csf never re-adds a mark on its own.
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
        if (UsesDefaultSerialization(
            whitespace))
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
                whitespace
                    .Utf8Bom,
                cancellationToken);
    }

    // LF, a final newline and the canonical encoding take WriteAsync; any override takes
    // WriteFinalizedAsync, which writes the text as it is.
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
        bool ProjectHasApproximateTfmReferences,
        bool SemanticModelNeeded,
        CancellationToken CancellationToken);
}
