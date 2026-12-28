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
/// Outcome of formatting one file. <see cref="Warnings"/> is what the run says about the
/// file without failing it (a file left as written, a branch not formatted).
/// <see cref="FormattedText"/> is the final text when the caller asked for it
/// (<c>captureText</c> in <see cref="FormatRunner.FormatAsync"/>): a run over standard
/// input writes it to standard output in place of the file. <see cref="OriginalText"/> comes
/// with it for a file that would change: the text as it was read, which
/// <c>--check --diff</c> prints the difference from. <see cref="ErrorLine"/> and
/// <see cref="ErrorColumn"/>, counted from one, say where in the file an error is, for the
/// errors that have a place: a syntax error, a comment csf cannot keep.
/// </summary>
public sealed record FormatResult(
    string Path,
    FormatStatus Status,
    int? ErrorColumn = null,
    int? ErrorLine = null,
    string? ErrorMessage = null,
    string? FormattedText = null,
    string? OriginalText = null,
    IReadOnlyList<string>? Warnings = null,
    WhitespaceOptions? Whitespace = null)
{
    public IReadOnlyList<string> Warnings { get; init; }
        = Warnings ?? [];
}

/// <summary>
/// Orchestrates a single file through the pipeline:
///   read → parse → CSharpDocBuilder → DocRenderer → round-trip-check → write/check.
/// </summary>
public sealed partial class FormatRunner
{
    // What a refusal ends with when csf wrote nothing.
    private const string LeftAsItIs
        = "; file left as it is";

    // Rounds of branch passes (spec § 14) before csf gives up on a file's #if branches
    // settling and keeps the default configuration's output.
    private const int MaxBranchRounds
        = 3;

    // A conformant file settles in one pass, most others in two (a syntactic rewrite that
    // enables a semantic rule); the cap stops a file that oscillates, which keeps its last
    // output and gets a warning.
    private const int MaxFixpointPasses
        = 5;

    // What a refusal ends with when csf wrote the parameter reorder's text, and no more.
    private const string WroteTheParameterReorder
        = "; wrote the parameter reorder only, the file could not be formatted";

    /// <summary>
    /// Test-only seam: when set on the calling async flow, the function is asked for each
    /// file csf is about to format, and what it returns is thrown in place of formatting the
    /// file, so a test can drive every kind of refusal without a construct csf cannot format
    /// to lean on.
    /// </summary>
    internal static readonly AsyncLocal<Func<string, Exception?>?>
        RefusalForTesting
            = new();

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
    /// final text in <see cref="FormatResult.FormattedText"/> instead of writing it, and for
    /// a file that would change the text it was compared to as well.
    /// <paramref name="parameterReorderSource"/> is the text the cross-file parameter reorder
    /// alone made of the file, null when it left the file alone: a file csf refuses stays
    /// exactly as it is, unless that reorder changed it, and then it gets this text and no
    /// more, so that it still matches the callers the reorder rewrote in other files
    /// (<see cref="RefusedAsync"/>).
    /// </summary>
    public async Task<FormatResult> FormatAsync(
        bool checkOnly,
        string path,
        bool captureText = false,
        string? parameterReorderSource = null,
        string? presuppliedSource = null,
        string? sourceText = null,
        bool useWorkspace = true,
        SourceFile? alreadyRead = null,
        CancellationToken cancellationToken = default)
    {
        // The file's text once it is read, for an error that names a line of it.
        string? fileText
            = null;

        // What a refusal writes in place of the file: the parameter reorder's text, when that
        // reorder changed the file and the run writes files; null leaves the file as it is.
        string? keptOnRefusal
            = null;

        // True from the moment csf writes the formatted text: an error past it is the write's,
        // not a refusal, and the file is not written a second time.
        var isWriting
            = false;

        try
        {
            var sourceFile
                = await ReadSourceAsync(
                    path,
                    sourceText,
                    alreadyRead,
                    cancellationToken);

            var originalText
                = sourceFile.Text;

            fileText
                = originalText;

            keptOnRefusal
                = !checkOnly
                && !captureText
                && parameterReorderSource is not null
                && parameterReorderSource != originalText
                ? parameterReorderSource
                : null;

            var inputText
                = presuppliedSource ?? originalText;

            var formattedText
                = FormatText(
                    inputText,
                    originalText,
                    path,
                    useWorkspace,
                    cancellationToken);

            if (formattedText.LeftAlone is { } leftAlone)
            {
                return leftAlone;
            }

            var output
                = formattedText.Output;

            if (output.Failure is { } roundTripFailure)
            {
                MaybeDumpRoundTripFailureArtifacts(
                    output.Formatted,
                    path,
                    output.RewrittenRoot);

                return await RefusedAsync(
                    originalText,
                    keptOnRefusal,
                    path,
                    text => Refusal.For(
                        roundTripFailure,
                        text),
                    cancellationToken);
            }

            // The line ending and final newline are applied only past the round-trip check,
            // which compared LF text: CRLF beforehand would fail it on the trivia mismatch.
            var finalized
                = FinalizeWhitespace(
                    output.Formatted,
                    formattedText.Whitespace);

            isWriting
                = true;

            return await FinishAsync(
                captureText,
                checkOnly,
                finalized,
                sourceFile.InputEncoding,
                originalText,
                path,
                output.Warnings,
                formattedText.Whitespace,
                cancellationToken);
        }
        catch (Exception ex)
        when (fileText is not null
            && !isWriting
            && ex is not OperationCanceledException)
        {
            // csf read the file and could not format it: a refusal like the round-trip
            // check's.
            return await RefusedAsync(
                fileText,
                keptOnRefusal,
                path,
                text => RefusalFor(
                    ex,
                    text),
                cancellationToken);
        }
        catch (Exception ex)
        {
            // The file could not be read or written, or the run was cancelled.
            return new FormatResult(
                path,
                FormatStatus.Errored,
                ErrorMessage: ex.Message);
        }
    }

    private static async Task<SourceFile> ReadSourceAsync(
        string path,
        string? sourceText,
        SourceFile? alreadyRead,
        CancellationToken cancellationToken)
    {
        if (sourceText is not null)
        {
            return new SourceFile(
                path,
                SourceEncoding.Utf8Bom,
                sourceText);
        }

        return alreadyRead
            ?? await SourceFileReader.ReadAsync(
                path,
                cancellationToken);
    }

    /// <summary>
    /// Formats a file's text: <paramref name="inputText"/>, which is
    /// <paramref name="originalText"/> or what the pre-pass made of it.
    /// </summary>
    private FormattedText FormatText(
        string inputText,
        string originalText,
        string path,
        bool useWorkspace,
        CancellationToken cancellationToken)
    {
        // csf's own off-switch (spec § 15): `// @csformat-skip` before the file's first
        // token leaves the whole file untouched. The parameter reorder already left it
        // alone (ReorderPlanner blocks whatever a skipped file declares or calls), so any
        // text the pre-pass supplied for it is the member reorder's and is dropped too.
        if (IsSkipped(
            originalText,
            path))
        {
            return new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.NoChange));
        }

        var csfOptions
            = _resolver?.For(path)
            ?? CsfOptions.Default;

        // Generated files are never formatted (spec § 15): the `.editorconfig` key
        // `generated_code` decides, or else the file's name or `<auto-generated>` header
        // does (GeneratedCode). As for a skipped file, the parameter reorder already left
        // it alone (ReorderPlanner blocks whatever a generated file declares or calls), so
        // any text the pre-pass supplied for it is dropped too.
        if (IsProjectFile(path)
            ? IsGeneratedProjectFile(
                csfOptions,
                originalText,
                path)
            : GeneratedCode.IsGenerated(
                csfOptions.RawKeys,
                path,
                originalText))
        {
            return new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.NoChange));
        }

        // csf keeps the file's own line endings (spec § 1): the pipeline runs on LF text
        // and the file's kind is restored when the output is finalized, so a CRLF checkout
        // formats exactly like an LF one. `end_of_line` only decides for a file with no
        // line break yet. A file mixing kinds is left alone.
        var lineEndingStyle
            = LineEndings.Detect(inputText);

        if (lineEndingStyle == LineEndingStyle.Mixed)
        {
            return new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.NoChange,
                    Warnings: [
                        """left unchanged: the file mixes line endings (CRLF and LF, or a lone CR); csf keeps each file's own line endings and cannot tell which this file means""",
                    ]));
        }

        var whitespace
            = csfOptions.Whitespace with
            {
                LineEnding
                    = LineEndings.Effective(
                        csfOptions
                            .Whitespace
                            .LineEnding,
                        lineEndingStyle),
            };

        if (IsProjectFile(path))
        {
            return FormatProjectFile(
                csfOptions,
                originalText,
                path,
                LineEndings.ForPipeline(
                    lineEndingStyle,
                    inputText),
                whitespace);
        }

        if (IsView(path))
        {
            return FormatView(
                csfOptions,
                path,
                LineEndings.ForPipeline(
                    lineEndingStyle,
                    inputText),
                whitespace,
                cancellationToken);
        }

        var pipelineText
            = WithTheLastDocCommentEnded(
                LineEndings.ForPipeline(
                    lineEndingStyle,
                    inputText));

        var parsedFile
            = ParseAsItsBuildDoes(
                path,
                pipelineText,
                useWorkspace,
                cancellationToken);

        var syntaxTree
            = parsedFile.SyntaxTree;

        var branchConfigurations
            = BranchConfigurations.For(
                syntaxTree.GetRoot(cancellationToken));

        // A construct closed inside an `#if` branch does not parse with the branch off, though
        // every build that turns it on compiles the file.
        var parsesInABranchOnly
            = parsedFile
                .ParseErrors
                .Count
            > 0;

        if (parsesInABranchOnly
            && !branchConfigurations.Any(
                symbols => !MalformedTreeDiagnostics.AnyIn(
                    CSharpSyntaxTree.ParseText(
                        pipelineText,
                        BranchParseOptions(
                            parsedFile.ParseOptions,
                            symbols),
                        cancellationToken: cancellationToken),
                    cancellationToken)))
        {
            return new FormattedText(
                ParseErrorResult(
                    parsedFile.ParseErrors,
                    path));
        }

        // A whole-file `#if SYMBOL` wrap parses as an empty compilation unit plus disabled
        // text: the default configuration has nothing to format. The branch passes format
        // its body under a symbol set that turns it on; only a body no set can turn on is
        // left as written.
        var entirelyInactive
            = IsEntirelyInactiveFile(syntaxTree);

        if (entirelyInactive
            && branchConfigurations.Count == 0)
        {
            return new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.NoChange,
                    Warnings: [
                        """left unchanged: the file's entire body is inactive with no symbols defined (whole-file #if wrap), and no symbol set its #if conditions use turns it on""",
                    ]));
        }

        if (RefusalForTesting.Value?.Invoke(path) is { } refusalForTesting)
        {
            throw refusalForTesting;
        }

        var inputs
            = ResolvePassInputs(
                branchConfigurations,
                csfOptions,
                parsedFile.ParseOptions,
                path,
                parsedFile.ReadAsItsBuildDoes
                    && AnySemanticRuleIsOn(csfOptions),
                syntaxTree,
                useWorkspace,
                cancellationToken);

        return new FormattedText(
            LeftAlone: null,
            FormatKeepingEveryBranch(
                entirelyInactive || parsesInABranchOnly,
                inputs,
                pipelineText),
            whitespace);
    }

    /// <summary>
    /// The file's text at a fixed point of the default configuration and then of every other
    /// one (<see cref="WithEveryBranchFormatted"/>), or the round-trip failure that stopped it.
    /// With <paramref name="nothingInTheDefault"/> the default configuration has nothing to format
    /// (the whole file is inactive in it) or does not parse, and only the others are formatted.
    /// </summary>
    /// <remarks>
    /// The per-file transform is not idempotent in one pass: a syntactic rewrite (a case body
    /// braced) can enable a semantic rule that already ran in the same pass. So it runs until
    /// the rendered text is stable, and one csf run leaves a file that --check accepts; a
    /// conformant file renders to itself in one pass. The seed is the raw text, not
    /// LF-normalized: the per-pass round-trip check compares the LF render to the pass's
    /// rewritten tree, and on a CRLF file that tree's XML-doc newline token is <c>\r\n</c>
    /// where the render has <c>\n</c>, which the check must see (normalizing the seed would
    /// hide it and let a broken render through). Convergence is therefore compared
    /// newline-insensitively, so a conformant CRLF file still settles in one.
    /// </remarks>
    // A `///` comment holds its line break: one that ends the file without a break would
    // gain it in the output, a token the source does not have.
    private static string WithTheLastDocCommentEnded(
        string text)
        => !text.EndsWith('\n')
        && text[
            (text.LastIndexOf('\n')
                + 1)..]
            .Contains(
                "///",
                StringComparison.Ordinal)
        ? $"{text}\n"
        : text;

    /// <summary>
    /// Parses the text at the language version the file's project compiles it at, or at
    /// Roslyn's newest where the project's version cannot parse it.
    /// </summary>
    private static ParsedFile ParseAsItsBuildDoes(
        string path,
        string pipelineText,
        bool useWorkspace,
        CancellationToken cancellationToken)
    {
        // Roslyn binds a tree at the tree's own version, whose default is the newest, under
        // which older code reads differently (from C# 14, `field` in an accessor is the
        // property's backing field). Null in single-file mode.
        var parseOptions
            = useWorkspace
            && SemanticModelProvider.LanguageVersionFor(
                path) is { } languageVersion
            ? CSharpParseOptions.Default
                .WithLanguageVersion(languageVersion)
            : null;

        var parsedFile
            = Parse(
                parseOptions,
                path,
                pipelineText,
                cancellationToken);

        // A program of one file (`dotnet run app.cs`) starts with `#!` or `#:` lines, which
        // Roslyn takes only when told that the file is one. A project that holds such a file
        // does not compile it, so there no semantic rule touches it.
        if (parsedFile
            .ParseErrors
            .Any(IsAboutAFileBasedProgram))
        {
            return Parse(
                (parseOptions ?? CSharpParseOptions.Default)
                    .WithFeatures(
                        [
                            new(
                                "FileBasedProgram",
                                "true"),
                        ]),
                path,
                pipelineText,
                cancellationToken) with
            {
                ReadAsItsBuildDoes = parseOptions is null,
            };
        }

        if (parsedFile
            .ParseErrors
            .Count
            == 0
            || parseOptions is null)
        {
            return parsedFile;
        }

        // Text the project's version cannot parse is code its build never compiles at that
        // version, such as a C# 14 extension block in an #else branch the build turns off. Such
        // a file is parsed at Roslyn's newest version to format it, but csf cannot read it as
        // its build does, so no semantic rule touches it: the newest parse reads some text
        // otherwise even when bound at the project's version.
        return Parse(
            parseOptions: null,
            path,
            pipelineText,
            cancellationToken) with
        {
            ReadAsItsBuildDoes = false,
        };
    }

    private static ParsedFile Parse(
        CSharpParseOptions? parseOptions,
        string path,
        string pipelineText,
        CancellationToken cancellationToken)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                pipelineText,
                cancellationToken: cancellationToken,
                options: parseOptions,
                path: path);

        return new ParsedFile(
            MalformedTreeDiagnostics.In(
                syntaxTree,
                cancellationToken),
            parseOptions,
            ReadAsItsBuildDoes: true,
            syntaxTree);
    }

    // Parsed with the file's path, so SemanticModelProvider.ForSingleTree can find the
    // workspace's compilation for it.
    // CS9298: `#:` outside such a program; CS9314: `#!` outside one or a script.
    private static bool IsAboutAFileBasedProgram(
        Diagnostic diagnostic)
        => diagnostic.Id is "CS9298" or "CS9314";

    /// <summary>
    /// The result for a file that parses neither with no symbols defined nor with an
    /// <c>#if</c> branch of its own turned on.
    /// </summary>
    private static FormatResult ParseErrorResult(
        List<Diagnostic> parseErrors,
        string path)
    {
        var position
            = parseErrors[0]
                .Location
                .GetLineSpan()
                .StartLinePosition;

        return new FormatResult(
            path,
            FormatStatus.Errored,
            ErrorColumn: position.Character + 1,
            ErrorLine: position.Line + 1,
            ErrorMessage: $"parse error: {parseErrors[0].Id}: {parseErrors[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// True when the file parses to an empty compilation unit while its source carries
    /// disabled text: the whole-file <c>#if SYMBOL</c> wrap.
    /// </summary>
    private static bool IsEntirelyInactiveFile(
        SyntaxTree syntaxTree)
        => syntaxTree.GetRoot() is CompilationUnitSyntax
        {
            Members.Count: 0,
            Externs.Count: 0,
            Usings.Count: 0,
            AttributeLists.Count: 0,
        } root
        && root
            .DescendantTrivia(descendIntoTrivia: true)
            .Any(
                trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia));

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
            = SemanticModelProvider
                .CurrentWorkspaceDeadCandidateFiles is not { } deadCandidateFiles
            || deadCandidateFiles.Contains(path);

        return new PassInputs(
            BranchConfigurations: branchConfigurations,
            CancellationToken: cancellationToken,
            CsfOptions: csfOptions,
            DefaultParseOptions: defaultParseOptions,
            ExtraTfmModels: extraTfmModels,
            FileHasDeadMemberCandidates: fileHasDeadMemberCandidates,
            LanguageGates: languageGates,
            LayoutOnly: false,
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
        if (!semanticModelNeeded || !useWorkspace)
        {
            return [];
        }

        return SemanticModelProvider.AllModelsForTree(syntaxTree)
            .Skip(1)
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
        if (!semanticModelNeeded || !useWorkspace)
        {
            return false;
        }

        return SemanticModelProvider.ProjectHasApproximateTfmReferences(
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
            || SemanticModelProvider.Allows(
                feature,
                path);

        return new LanguageGates(
            CollectionExpressions: Allows(
                LanguageFeature.CollectionExpressions),
            FileScopedNamespaces: Allows(LanguageFeature.FileScopedNamespaces),
            NewlinesInInterpolations: Allows(
                LanguageFeature.NewlinesInInterpolations),
            NotPattern: Allows(LanguageFeature.NotPattern),
            RawStringLiterals: Allows(LanguageFeature.RawStringLiterals),
            SwitchExpression: Allows(LanguageFeature.SwitchExpression),
            TargetTypedDefault: Allows(LanguageFeature.TargetTypedDefault),
            TargetTypedNew: Allows(LanguageFeature.TargetTypedNew),
            TypePattern: Allows(LanguageFeature.TypePattern));
    }

    /// <summary>
    /// Whether the member reorder or an enabled semantic rule asks for a semantic model; it is
    /// bound only then. Without a workspace SemanticModelProvider.ForSingleTree binds against
    /// the BCL and the SDK's implicit usings, which every rewriter's own safety floor allows
    /// for.
    /// </summary>
    private bool AnySemanticRuleIsOn(
        CsfOptions csfOptions)
        // RuleIds is taken with every version gate open, so an empty set means every rule
        // is off whatever the language version.
        => _isMemberReorderEnabled
        || SemanticRewriterPipeline.RuleIds(csfOptions.DisabledRuleIds)
            .Count
            > 0;

    /// <summary>
    /// A rewrite sees one configuration. Where an <c>#if</c> branch opens a brace the code
    /// behind <c>#endif</c> closes, or ends a list that goes on there, a rewrite that is right
    /// for the branch it sees can leave another branch without its brace or comma. The file is
    /// then laid out with no rewrite at all, which keeps every token of every branch, and is
    /// left as it is if even that breaks one.
    /// </summary>
    private static FixedPoint FormatKeepingEveryBranch(
        bool nothingInTheDefault,
        in PassInputs inputs,
        string pipelineText)
    {
        var defaultParseOptions
            = inputs.DefaultParseOptions;

        var rewritten
            = FormatEveryConfiguration(
                nothingInTheDefault,
                inputs,
                pipelineText);

        if (inputs
            .BranchConfigurations
            .Count
            == 0)
        {
            return rewritten;
        }

        List<CSharpParseOptions> configurations
            =
            [
                BranchParseOptions(
                    defaultParseOptions,
                    []),
                ..inputs
                    .BranchConfigurations
                    .Select(
                        symbols => BranchParseOptions(
                            defaultParseOptions,
                            symbols)),
            ];

        // A rewrite that carries an `#if` away from its `#endif` fails the round-trip check.
        var broken
            = rewritten.RoundTripFailed
            ? "no symbols"
            : BranchCheck.Broken(
                rewritten.Formatted,
                configurations,
                pipelineText,
                inputs.CancellationToken);

        if (broken is null)
        {
            return rewritten;
        }

        var laidOut
            = FormatEveryConfiguration(
                nothingInTheDefault,
                inputs with
                {
                    LayoutOnly = true,
                },
                pipelineText);

        if (!laidOut.RoundTripFailed
            && BranchCheck.Broken(
                laidOut.Formatted,
                configurations,
                pipelineText,
                inputs.CancellationToken) is null)
        {
            return laidOut with
            {
                Warnings
                    =
                    [
                        ..laidOut.Warnings,
                        $"changed the layout only: csf's rewrites would change what is compiled with {broken} defined",
                    ],
            };
        }

        if (rewritten.RoundTripFailed)
        {
            return rewritten;
        }

        return new FixedPoint(
            Failure: null,
            Formatted: pipelineText,
            ReachedFixedPoint: true,
            RewrittenRoot: null!,
            Warnings: [
                $"left unchanged: csf's changes would change what is compiled with {broken} defined",
            ]);
    }

    private static FixedPoint FormatEveryConfiguration(
        bool nothingInTheDefault,
        in PassInputs inputs,
        string pipelineText)
    {
        var defaultConfiguration
            = nothingInTheDefault
            ? new FixedPoint(
                Failure: null,
                Formatted: pipelineText,
                ReachedFixedPoint: true,
                RewrittenRoot: null!,
                Warnings: [])
            : RunToFixedPoint(
                branchPass: false,
                inputs: inputs,
                parseOptions: inputs.DefaultParseOptions,
                startText: pipelineText);

        if (defaultConfiguration.RoundTripFailed)
        {
            return defaultConfiguration;
        }

        // A file that never settled within the cap keeps its last output; the warning makes
        // the oscillation visible without failing the run.
        if (!defaultConfiguration.ReachedFixedPoint)
        {
            return defaultConfiguration with
            {
                Warnings
                    =
                    [
                        ..defaultConfiguration.Warnings,
                        $"formatter did not reach a fixed point in {MaxFixpointPasses} passes; output may differ on re-format",
                    ],
            };
        }

        var (formatted,
             warnings)
            = WithEveryBranchFormatted(
                checkDefault: !nothingInTheDefault,
                defaultFormatted: defaultConfiguration.Formatted,
                defaultWarnings: defaultConfiguration.Warnings,
                inputs: inputs);

        return defaultConfiguration with
        {
            Formatted = formatted,
            Warnings = warnings,
        };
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
        if (inputs
            .BranchConfigurations
            .Count
            == 0)
        {
            return (defaultFormatted,
                    defaultWarnings);
        }

        var current
            = defaultFormatted;

        List<string> skipped
            = new();

        for (var round = 1;
             round <= MaxBranchRounds;
             round++)
        {
            var roundStart
                = NormalizeNewlines(current);

            skipped.Clear();

            foreach (var symbols in inputs.BranchConfigurations)
            {
                var parseOptions
                    = BranchParseOptions(
                        inputs.DefaultParseOptions,
                        symbols);

                var shown
                    = string.Join(
                        ", ",
                        symbols);

                if (!Parses(
                    inputs,
                    parseOptions,
                    current))
                {
                    skipped.Add(
                        $"left the #if branches on under {shown} as written: the file does not parse with those symbols defined");

                    continue;
                }

                var branchPass
                    = RunToFixedPoint(
                        branchPass: true,
                        inputs: inputs,
                        parseOptions: parseOptions,
                        startText: current);

                if (branchPass.RoundTripFailed || !branchPass.ReachedFixedPoint)
                {
                    skipped.Add(
                        branchPass.Failure is { } branchFailure
                            ? $"left the #if branches on under {shown} as written: round-trip check failed ({branchFailure.Reason})"
                            : $"left the #if branches on under {shown} as written: formatting them did not reach a fixed point");

                    continue;
                }

                current
                    = branchPass.Formatted;
            }

            if (checkDefault)
            {
                var check
                    = RunToFixedPoint(
                        branchPass: false,
                        inputs: inputs,
                        parseOptions: inputs.DefaultParseOptions,
                        startText: current);

                if (check.RoundTripFailed || !check.ReachedFixedPoint)
                {
                    break;
                }

                current
                    = check.Formatted;
            }

            if (NormalizeNewlines(current)
                == roundStart)
            {
                return (current,
                        [
                            ..defaultWarnings,
                            ..skipped,
                        ]);
            }
        }

        return (defaultFormatted,
                [
                    ..defaultWarnings,
                    """left the #if branches that are off with no symbols defined as written: formatting them did not settle""",
                ]);
    }

    // At Roslyn's newest version: a branch pass binds nothing, and a branch can hold code
    // only a newer target compiles.
    private static CSharpParseOptions BranchParseOptions(
        CSharpParseOptions? defaultParseOptions,
        IReadOnlyList<string> symbols)
        => CSharpParseOptions.Default
            .WithFeatures(
                (defaultParseOptions ?? CSharpParseOptions.Default).Features)
            .WithPreprocessorSymbols(symbols);

    private static bool Parses(
        in PassInputs inputs,
        CSharpParseOptions parseOptions,
        string text)
        => !MalformedTreeDiagnostics.AnyIn(
            CSharpSyntaxTree.ParseText(
                text,
                cancellationToken: inputs.CancellationToken,
                options: parseOptions),
            inputs.CancellationToken);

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
                Failure: null,
                Formatted: startText,
                ReachedFixedPoint: false,
                RewrittenRoot: null!,
                Warnings: []);

        for (var pass = 1;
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
                (passFormatted,
                 passRewrittenRoot,
                 passWarnings)
                    = FormatOnce(
                        branchPass: branchPass,
                        concatMergeLedger: concatMergeLedger,
                        inputs: inputs,
                        parseOptions: parseOptions,
                        text: passText);
            }
            while (concatMergeLedger.ExcludeMergesPastTheLimit(
                passFormatted,
                inputs.MaxLineLength));

            var tsRoundTrip
                = PerfTimers.Now();

            var passFailure
                = RoundTripCheck.Failure(
                    passFormatted,
                    passRewrittenRoot.SyntaxTree,
                    parseOptions);

            PerfTimers.Add(
                PerfPhase.RoundTrip,
                tsRoundTrip);

            // A comment or directive the layout has no place for goes back between the two
            // tokens it stood between, and the result is checked in the same way.
            if ((passFailure is not null
                || CommentReturn.MayHoldAnIndentedDirective(passFormatted))
                && CommentReturn.LayOut(
                    passFormatted,
                    LayoutOf(inputs),
                    parseOptions,
                    passRewrittenRoot) is { } withEveryComment)
            {
                var secondFailure
                    = RoundTripCheck.Failure(
                        withEveryComment,
                        passRewrittenRoot.SyntaxTree,
                        parseOptions);

                if (secondFailure is null)
                {
                    passFormatted
                        = withEveryComment;

                    passFailure
                        = null;
                }
            }

            if (passFailure is not null)
            {
                return new FixedPoint(
                    Failure: passFailure,
                    Formatted: passFormatted,
                    ReachedFixedPoint: false,
                    RewrittenRoot: passRewrittenRoot,
                    Warnings: passWarnings);
            }

            // A string already in `+` pieces whose piece runs past the limit at the
            // indent csf gave it is re-cut to fit (spec § 12). It runs on the checked
            // render, as only rendered text tells a piece's column; the next pass lays
            // the new pieces out and checks them, and the run's value is kept.
            if (inputs
                .CsfOptions
                .RuleEnabled(StringPieceRecut.RuleId)
                && !inputs.LayoutOnly)
            {
                passFormatted
                    = StringPieceRecut.Apply(
                        inputs.MaxLineLength,
                        parseOptions,
                        passFormatted);
            }

            // Newline-insensitive: on the first pass passText may still be the raw CRLF seed.
            var reached
                = passFormatted
                == NormalizeNewlines(passText);

            lastPass
                = new FixedPoint(
                    Failure: null,
                    Formatted: passFormatted,
                    ReachedFixedPoint: reached,
                    RewrittenRoot: passRewrittenRoot,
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
            = CSharpSyntaxTree.ParseText(
                text,
                cancellationToken: inputs.CancellationToken,
                options: parseOptions,
                path: inputs.Path);

        PerfTimers.Add(
            PerfPhase.Parse,
            tsParse);

        var passRoot
            = (CompilationUnitSyntax)passTree.GetRoot(inputs.CancellationToken);

        // Bound to this pass's tree: a model from an earlier pass throws or silently degrades
        // on the new nodes.
        var tsBindPrimary
            = PerfTimers.Now();

        // A branch pass binds nothing: the semantic rules follow the default
        // configuration alone (spec § 14).
        var passModel
            = inputs.SemanticModelNeeded && !branchPass
            ? SemanticModelProvider.ForSingleTree(passTree)
            : null;

        PerfTimers.Add(
            PerfPhase.BindPrimary,
            tsBindPrimary);

        if (inputs.LayoutOnly)
        {
            return (LayOut(
                        inputs: inputs,
                        rewriteFinalModel: passModel,
                        rewrittenRoot: passRoot),
                    passRoot,
                    []);
        }

        var tsRewrite
            = PerfTimers.Now();

        var passRewrittenRoot
            = CSharpDocBuilder.Rewrite(
                codeMovesAllowed: !branchPass,
                collectionExpressionsAllowed: inputs
                    .LanguageGates
                    .CollectionExpressions,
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
                stringValuesOfTheRun: () => SemanticModelProvider
                    .CurrentWorkspaceStringValues,
                switchExpressionAllowed: inputs
                    .LanguageGates
                    .SwitchExpression,
                targetTypedDefaultAllowed: inputs
                    .LanguageGates
                    .TargetTypedDefault,
                targetTypedNewAllowed: inputs
                    .LanguageGates
                    .TargetTypedNew,
                typePatternsAllowed: inputs
                    .LanguageGates
                    .TypePattern,
                warnings: out var passWarnings,
                // unused_private_member removes code on proven non-usage, so it fires on a
                // fully sound workspace only (false in single-file mode). Read here because
                // Csf.Layout cannot see SemanticModelProvider.
                workspaceIsFullySound: SemanticModelProvider
                    .CurrentWorkspaceIsFullySound);

        PerfTimers.Add(
            PerfPhase.Rewrite,
            tsRewrite);

        var passFormatted
            = LayOut(
                inputs: inputs,
                rewriteFinalModel: passRewriteFinalModel,
                rewrittenRoot: passRewrittenRoot);

        return (passFormatted,
                passRewrittenRoot,
                passWarnings);
    }

    // The layout of a rewritten tree that differs from the pass's own only in its comments.
    private static Func<CompilationUnitSyntax, string> LayoutOf(
        PassInputs inputs)
        => root => LayOut(
            inputs: inputs,
            rewriteFinalModel: null,
            rewrittenRoot: root);

    // Builds the doc of an already rewritten tree and renders it to LF text.
    private static string LayOut(
        in PassInputs inputs,
        SemanticModel? rewriteFinalModel,
        CompilationUnitSyntax rewrittenRoot)
    {
        var tsBindRender
            = PerfTimers.Now();

        if (inputs.ViewValueNames is { } viewValueNames)
        {
            return NormalizeNewlines(
                new DocRenderer(
                    SpecConstants.IndentWidthRazor,
                    inputs.MaxLineLength)
                    .Render(
                        CSharpDocBuilder.BuildInView(
                            rewrittenRoot,
                            viewValueNames)));
        }

        // The chain layout (spec § 4) tells a type receiver from a value one through a model
        // bound to the rewritten tree, which the rewrite-time model is not once a rewrite
        // changed it.
        var passRenderModel
            = RenderModelFor(
                rewriteFinalModel: rewriteFinalModel,
                rewrittenRoot: rewrittenRoot);

        PerfTimers.Add(
            PerfPhase.BindRender,
            tsBindRender);

        var tsBuild
            = PerfTimers.Now();

        var passDoc
            = CSharpDocBuilder.Build(
                rewrittenRoot,
                passRenderModel,
                inputs
                    .LanguageGates
                    .NewlinesInInterpolations,
                separateImportDirectiveGroups: inputs
                    .CsfOptions
                    .SeparateImportDirectiveGroups);

        PerfTimers.Add(
            PerfPhase.Build,
            tsBuild);

        DocRenderer passDocRenderer
            = new();

        // Roslyn's NormalizeWhitespace, which visitors splice in, breaks lines with \r\n
        // whatever the OS, while the renderer writes \n; normalized here so the text compared
        // and checked is the text written.
        var tsRender
            = PerfTimers.Now();

        var formatted
            = NormalizeNewlines(
                passDocRenderer.Render(passDoc));

        PerfTimers.Add(
            PerfPhase.Render,
            tsRender);

        return formatted;
    }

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
    /// The model for the render phase: <paramref name="rewriteFinalModel"/> when its tree is
    /// the rewritten tree itself (the syntactic pipeline changed nothing), else a fresh bind,
    /// since GetSymbolInfo rejects nodes of another tree and the chain layout would silently
    /// lose its receiver classification.
    /// </summary>
    private static SemanticModel? RenderModelFor(
        SemanticModel? rewriteFinalModel,
        CompilationUnitSyntax rewrittenRoot)
    {
        // Without a workspace ForSingleTree binds against the BCL and the SDK's implicit
        // usings; where the model has no symbol for a receiver (the project's own types), the
        // classifier falls back to the identifier's casing.
        if (rewriteFinalModel is not null
            && ReferenceEquals(
                rewriteFinalModel.SyntaxTree,
                rewrittenRoot.SyntaxTree))
        {
            return rewriteFinalModel;
        }

        return SemanticModelProvider.ForSingleTree(rewrittenRoot.SyntaxTree);
    }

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
        if (Environment.GetEnvironmentVariable("CSF_DEBUG_DUMP_BROKEN")
            != "1")
        {
            return;
        }

        File.WriteAllText(
            $"{path}.csf-broken",
            formatted);

        File.WriteAllText(
            $"{path}.csf-rewritten",
            rewrittenRoot.ToFullString());

        File.WriteAllText(
            $"{path}.csf-broken.norm",
            CSharpSyntaxTree.ParseText(formatted)
                .GetRoot()
                .NormalizeWhitespace()
                .ToFullString());

        File.WriteAllText(
            $"{path}.csf-rewritten.norm",
            rewrittenRoot
                .NormalizeWhitespace()
                .ToFullString());
    }

    // Where every refusal ends. A refused file stays exactly as it is, unless the parameter
    // reorder changed it: that reorder rewrote its callers in other files as well, so the file
    // gets the reorder's text and no more (`keptText`, written as it is, like a caller outside
    // the paths given) and still matches them. `said` gives the sentence, and the line it is
    // about, for a text of the file: the line named is the one in the file as the run leaves
    // it.
    private static async Task<FormatResult> RefusedAsync(
        string fileText,
        string? keptText,
        string path,
        Func<string, (int? Line, string Sentence)> said,
        CancellationToken cancellationToken)
    {
        var (line,
             sentence)
            = said(
                keptText ?? fileText);

        if (keptText is null)
        {
            return new FormatResult(
                path,
                FormatStatus.Errored,
                ErrorLine: line,
                ErrorMessage: $"{sentence}{LeftAsItIs}");
        }

        try
        {
            await SourceFileWriter.WriteFinalizedAsync(
                keptText,
                path,
                utf8Bom: false,
                cancellationToken);
        }
        catch (Exception exception)
        {
            // Whatever stopped the write, a refusal reports and does not throw. The file
            // does not hold the reorder, so it may no longer match its callers.
            var (lineAsItIs,
                 sentenceAsItIs)
                = said(fileText);

            return new FormatResult(
                path,
                FormatStatus.Errored,
                ErrorLine: lineAsItIs,
                ErrorMessage: $"{sentenceAsItIs}; the parameter reorder could not be written ({exception.Message}), so calls in other files may no longer match this file");
        }

        return new FormatResult(
            path,
            FormatStatus.Errored,
            ErrorLine: line,
            ErrorMessage: $"{sentence}{WroteTheParameterReorder}");
    }

    /// <summary>
    /// Gives the LF renderer output the file's line ending; LF returns the input as it is.
    /// </summary>
    /// <remarks>
    /// The renderer ends the file with exactly one <c>\n</c>, so a CRLF file ends with exactly
    /// one <c>\r\n</c>.
    /// </remarks>
    private static string FinalizeWhitespace(
        string lfText,
        WhitespaceOptions whitespace)
        => whitespace.LineEnding == LineEnding.Crlf
        ? lfText.Replace(
            "\n",
            "\r\n")
        : lfText;

    /// <summary>
    /// Reports <see cref="FormatStatus.NoChange"/> or <see cref="FormatStatus.Changed"/>
    /// against the text on disk and writes the file, unless <paramref name="checkOnly"/> or
    /// <paramref name="captureText"/>, which puts the text in
    /// <see cref="FormatResult.FormattedText"/> instead, and beside it the text on disk of a
    /// file that would change.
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

        if (!checkOnly && !captureText)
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
            OriginalText: captureText
                ? originalText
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

        return !whitespace.Utf8Bom
            || inputEncoding == SourceEncoding.Utf8Bom
            || SourceEncodingPolicy.RunsByItself(formatted);
    }

    private static async Task WriteFinalizedAsync(
        string finalized,
        string path,
        WhitespaceOptions whitespace,
        CancellationToken cancellationToken)
    {
        // A view may end without a line break, which would be output of the page; a project
        // file's bytes are the ones its check has read.
        if (UsesDefaultSerialization(whitespace)
            && !IsView(path)
            && !IsProjectFile(path))
        {
            await SourceFileWriter.WriteAsync(
                path,
                finalized,
                cancellationToken);

            return;
        }

        await SourceFileWriter.WriteFinalizedAsync(
            finalized,
            path,
            whitespace.Utf8Bom,
            cancellationToken);
    }

    // LF and the canonical encoding take WriteAsync; any override takes WriteFinalizedAsync,
    // which writes the text as it is.
    private static bool UsesDefaultSerialization(
        WhitespaceOptions whitespace)
        => whitespace.LineEnding == LineEnding.Lf
        && !whitespace.Utf8Bom;

    // A rewriter that would drop or copy a comment is said with the comment's line.
    private static (int? Line, string Sentence) RefusalFor(
        Exception exception,
        string text)
        => exception switch
        {
            CommentCheckException commentCheck => Refusal.For(
                commentCheck,
                text),
            NotImplementedException => (
                null,
                $"unsupported syntax: {exception.Message}"),
            _ => (null,
                  exception.Message),
        };

    /// <summary>
    /// What formatting a text to its fixed point in one preprocessor configuration gave:
    /// the last pass's output, rewritten tree and warnings; whether the output stopped
    /// changing; and, when a pass failed the round-trip check, that the loop stopped there
    /// and why.
    /// </summary>
    private readonly record struct FixedPoint(
        RoundTripFailure? Failure,
        string Formatted,
        bool ReachedFixedPoint,
        CompilationUnitSyntax RewrittenRoot,
        IReadOnlyList<string> Warnings)
    {
        // The pass's output did not round-trip, and the loop stopped at it.
        public bool RoundTripFailed
            => Failure is not null;
    }

    /// <summary>
    /// What formatting a file's text gave: the result of a file csf does not format (a skip
    /// marker, generated code, a syntax error), else the output and how to write it.
    /// </summary>
    private readonly record struct FormattedText(
        FormatResult? LeftAlone,
        FixedPoint Output = default,
        WhitespaceOptions Whitespace = default!);

    /// <summary>
    /// The version-gated syntax upgrades the file's project's effective C# version allows
    /// (see <see cref="LanguageGatesFor"/>); every gate is true in single-file mode.
    /// </summary>
    private readonly record struct LanguageGates(
        bool CollectionExpressions,
        bool FileScopedNamespaces,
        bool NewlinesInInterpolations,
        bool NotPattern,
        bool RawStringLiterals,
        bool SwitchExpression,
        bool TargetTypedDefault,
        bool TargetTypedNew,
        bool TypePattern);

    /// <summary>
    /// The file's text as csf reads it: <paramref name="ParseOptions"/> are its project's, or
    /// null for Roslyn's newest version; <paramref name="ReadAsItsBuildDoes"/> is false when
    /// the project's version could not parse the text, and no semantic rule may touch it then.
    /// </summary>
    private readonly record struct ParsedFile(
        List<Diagnostic> ParseErrors,
        CSharpParseOptions? ParseOptions,
        bool ReadAsItsBuildDoes,
        SyntaxTree SyntaxTree);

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
        bool LayoutOnly,
        bool MemberReorderAllowed,
        string Path,
        bool ProjectHasApproximateTfmReferences,
        bool SemanticModelNeeded,
        CancellationToken CancellationToken,
        int MaxLineLength = SpecConstants.MaxLineLength,
        IReadOnlySet<string>? ViewValueNames = null);
}
