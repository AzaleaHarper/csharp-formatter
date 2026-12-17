using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// CLI bridge for the whole-set pre-passes. It loads the workspace, runs the
/// parameter reorder (<see cref="WholeSetParameterReorder"/>) over every project in
/// the enclosing solution, then the member reorder (<see cref="WholeSetMemberReorder"/>)
/// over the formatting scope, and returns the result split into in-scope rewrites
/// (fed to <see cref="FormatRunner"/>) and out-of-scope caller rewrites (written
/// directly by <see cref="Program"/>).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ProjectLoader"/> always returns whatever loaded — a
/// <see cref="WorkspaceModel"/> covering every project it could load, each carrying its
/// <see cref="ProjectSoundness"/>. The loaded model is returned via
/// <see cref="PrePassResult.WorkspaceModel"/> for the CALLER to publish to
/// <see cref="SemanticModelProvider"/> in its own AsyncLocal context — under the
/// AsyncLocal scoping (#207 M1), writes inside an awaited callee don't flow back to
/// the awaiter, so the caller must publish post-await for its parallel format loop to
/// see the workspace. The per-file cleanup rules then get rich per-project models
/// wherever a project loaded (degraded models carry errors, so each rule's own veto
/// skips an affected file). The parameter reorder runs unconditionally on that model
/// and self-limits to the reorder-safe (fully Sound) set; the member reorder — which
/// needs no references and touches no call sites — always runs. Only true file-only mode
/// (no project encloses the formatted files) yields a null model, where reorder cannot
/// run. <see cref="PrePassResult.ReorderDisabledReason"/> carries the degradation summary
/// (which projects loaded Degraded/Failed and why) whenever a model loaded, independent of
/// the reorder setting.
/// </para>
/// <para>
/// In-scope rewrites are handed to <see cref="FormatRunner"/> per file; the pre-pass
/// never writes them, so <c>--check</c> stays correct. Out-of-scope caller files are
/// returned separately for <see cref="Program"/> to write or, under <c>--check</c>,
/// to report.
/// </para>
/// <para>
/// The workspace-wide half (the plan, the universe rewrites, the fold, the summary and the
/// warnings) depends on the loaded model instance and the reorder switch alone; a warm
/// session keeps it per instance (<see cref="WorkspaceAnalysisCache"/>) and a run over an
/// unchanged workspace takes it back whatever files it formats. Only the scope's own work
/// (reading its files, the member reorder, the in/out-of-scope split) runs every time.
/// </para>
/// </remarks>
internal static class ParameterReorderPrePass
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRewrites
        = new Dictionary<string, string>();

    public static async Task<PrePassResult> RunAsync(
        IReadOnlyList<string> files,
        bool memberReorderEnabled,
        bool parameterReorderEnabled,
        IWorkspaceLoader? workspaceLoader = null)
    {
        var loader
            = workspaceLoader
                ?? ProjectWorkspaceLoader.Instance;

        var scope
            = files
                .Select(
                    Path.GetFullPath)
                .ToList();

        var loadedWorkspace
            = Load(
                loader,
                scope);

        // The workspace-wide half: kept by a warm session per model instance and reorder
        // switch, so a run over an unchanged workspace, whatever its scope, plans nothing.
        var (
            reorderDisabledReason,
            paramRewrites,
            workspaceModel,
            inactiveCodeWarnings)
            = ReorderAnalysis(
                loadedWorkspace,
                parameterReorderEnabled);

        SayInactiveCodeWarnings(
            inactiveCodeWarnings);

        var phaseTimings
            = PhaseTimingsRequested();

        var readStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var originalText
            = await ReadOriginalsAsync(
                scope);

        if (readStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   read originals: {readStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({scope
                        .Count} files)");
        }

        var memberReorderStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var inScope
            = MemberReorderInScope(
                memberReorderEnabled,
                originalText,
                paramRewrites,
                scope,
                workspaceModel);

        if (memberReorderStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   member-reorder scan: {memberReorderStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s");
        }

        var outOfScope
            = OutOfScopeRewrites(
                paramRewrites,
                scope);

        var deadCandidateStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var deadCandidateFiles
            = DeadCandidateFiles
                .For(
                    workspaceModel);

        if (deadCandidateStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   dead-candidate analysis: {deadCandidateStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({deadCandidateFiles?.Count ?? 0} candidate files)");
        }

        // Sub-phase detail for the [phase] lines above (loader thread-time sums,
        // pre-pass wall stages). No-op unless CSF_PHASE_TIMINGS=1.
        WorkspacePhaseTimers
            .Report(
                Console.Error);

        return new PrePassResult(
            inScope,
            outOfScope,
            reorderDisabledReason,
            workspaceModel,
            deadCandidateFiles,
            inactiveCodeWarnings,
            loadedWorkspace.Analyses);
    }

    // #308: the calls in inactive #if code that a reorder made cannot rewrite.
    private static void SayInactiveCodeWarnings(
        IReadOnlyList<InactiveCodeWarning>? inactiveCodeWarnings)
    {
        foreach (var warning in inactiveCodeWarnings
                ?? [])
        {
            Console
                .Error
                .WriteLine(
                    $"warning: {warning.Path}:{warning.Line}: {warning.Message}");
        }
    }

    private static async Task<Dictionary<string, string>> ReadOriginalsAsync(
        IReadOnlyList<string> scope)
    {
        Dictionary<string, string> originalText
            = new(
                StringComparer.Ordinal);

        foreach (string file in scope)
        {
            try
            {
                var sourceFile
                    = await SourceFileReader
                        .ReadAsync(
                            file);

                originalText[file]
                    = sourceFile
                        .Text;
            }
            catch (SourceEncodingException)
            {
                // Left out: FormatRunner reports the file and leaves it as it is, so no
                // reorder may change it either.
            }
        }

        return originalText;
    }

    // Every parameter-reorder rewrite whose file is NOT in the formatting scope —
    // a caller the reorder had to touch to keep the code compiling.
    private static Dictionary<string, string> OutOfScopeRewrites(
        IReadOnlyDictionary<string, string> paramRewrites,
        IReadOnlyList<string> scope)
    {
        HashSet<string> scopeSet
            = new(
                scope,
                StringComparer.Ordinal);

        Dictionary<string, string> outOfScope
            = new(
                StringComparer.Ordinal);

        foreach (var (path, text) in paramRewrites)
        {
            if (!scopeSet
                .Contains(
                    path))
            {
                outOfScope[path]
                    = text;
            }
        }

        return outOfScope;
    }

    /// <summary>
    /// The pre-pass for a run over standard input: <paramref name="text"/> stands for
    /// <paramref name="path"/>, whose workspace is loaded as for a run over the file, the
    /// session's kept analysis reused. The member reorder runs over the text; the parameter
    /// reorder does not run, as it rewrites the callers in other files, and a run over one
    /// buffer writes no file. The text's unused-member candidates are not known from the disk
    /// compilation, so the result carries no candidate set and the rule takes its full
    /// per-file path.
    /// </summary>
    public static PrePassResult RunForText(
        bool memberReorderEnabled,
        string path,
        string text,
        IWorkspaceLoader? workspaceLoader = null)
    {
        var loader
            = workspaceLoader
                ?? ProjectWorkspaceLoader.Instance;

        var fullPath
            = Path
                .GetFullPath(
                    path);

        List<string> scope =
        [
            fullPath
        ];

        var (
            reorderDisabledReason,
            _,
            workspaceModel,
            _)
            = ReorderAnalysis(
                Load(
                    loader,
                    scope),
                parameterReorderEnabled: false);

        Dictionary<string, string> originalText
            = new(
                StringComparer.Ordinal)
            {
                [fullPath] = text,
            };

        var inScope
            = MemberReorderInScope(
                memberReorderEnabled,
                originalText,
                EmptyRewrites,
                scope,
                workspaceModel);

        return new PrePassResult(
            inScope,
            EmptyRewrites,
            reorderDisabledReason,
            workspaceModel);
    }

    // The workspace-wide half of the pre-pass over the loaded model: the session's kept
    // analysis when it has one for this model instance and switch, else computed and kept
    // (a load of the run's own has no cache, and the analysis is computed as it always was).
    private static (string? DisabledReason, IReadOnlyDictionary<string, string> Rewrites, WorkspaceModel? WorkspaceModel, IReadOnlyList<InactiveCodeWarning> Warnings) ReorderAnalysis(
        LoadedWorkspace loadedWorkspace,
        bool parameterReorderEnabled)
    {
        if (loadedWorkspace
                .LoadResult
                .Model is not { } loadedModel)
        {
            // True file-only mode: no project for the scope. No workspace model to publish;
            // per-file rules use the BCL fallback and reorder cannot run.
            return (
                null,
                EmptyRewrites,
                null,
                []);
        }

        var analyses
            = loadedWorkspace
                .Analyses;

        if (analyses
                ?.ReorderAnalysisOf(
                    loadedModel,
                    parameterReorderEnabled) is { } keptAnalysis)
        {
            RunConsole
                .DaemonError
                .WriteLine(
                    "csf daemon: pre-pass reused");

            if (PhaseTimingsRequested())
            {
                Console
                    .Error
                    .WriteLine(
                        $"[phase]   parameter reorder: 0.00s ({keptAnalysis
                            .Rewrites
                            .Count} files rewritten; analysis reused)");
            }

            return (
                keptAnalysis
                    .DisabledReason,
                keptAnalysis
                    .Rewrites,
                keptAnalysis
                    .Model,
                keptAnalysis
                    .Warnings);
        }

        var analysisStopwatch
            = System
                .Diagnostics
                .Stopwatch
                .StartNew();

        var analysis
            = ParameterReorder(
                analyses,
                parameterReorderEnabled,
                loadedModel);

        if (analyses is not null)
        {
            analyses
                .KeepReorderAnalysis(
                    loadedModel,
                    parameterReorderEnabled,
                    analysis);

            // The daemon's log says what each run planned: the whole workspace after a load,
            // the rebuilt cone after a refresh.
            RunConsole
                .DaemonError
                .WriteLine(
                    parameterReorderEnabled
                        ? $"csf daemon: pre-pass planned {analyses
                            .LastPlannedCompilationCount} compilation(s), {analyses
                            .LastReusedCompilationCount} reused, {analysisStopwatch
                            .Elapsed
                            .TotalSeconds:F1}s"
                        : "csf daemon: pre-pass kept (reorder_parameters off)");
        }

        return (
            analysis
                .DisabledReason,
            analysis
                .Rewrites,
            analysis
                .Model,
            analysis
                .Warnings);
    }

    // Runs the parameter reorder over the whole universe of the loaded workspace. Returns the
    // per-file rewrites (path -> text, changed files only), the reason the reorder was skipped
    // (if it was), the model to publish, and the warnings the reorder raised. The CALLER
    // publishes the model via SemanticModelProvider in its own AsyncLocal context — under the
    // AsyncLocal refactor (#207 M1), writes inside an awaited callee don't flow back to the
    // awaiter, so publishing here would be invisible to the caller's parallel format loop.
    private static WorkspaceReorderAnalysis ParameterReorder(
        WorkspaceAnalysisCache? analyses,
        bool parameterReorderEnabled,
        WorkspaceModel workspaceModel)
    {
        var paramStopwatch
            = PhaseTimingsRequested()
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        try
        {
            // Gate ONLY the reorder run — the loaded model is always returned to the caller
            // so it can publish via SemanticModelProvider, feeding the rich per-project
            // SemanticModels to every per-file cleanup rule; the publish is not about
            // reorder. A config-disabled reorder therefore yields no rewrites but still
            // returns the model for the caller to publish.
            List<InactiveCodeWarning> inactiveCodeWarnings
                = new();

            var paramRewrites
                = parameterReorderEnabled
                    ? WholeSetParameterReorder
                        .Run(
                            workspaceModel,
                            analyses,
                            inactiveCodeWarnings)
                    : EmptyRewrites;

            if (paramStopwatch is not null)
            {
                Console
                    .Error
                    .WriteLine(
                        $"[phase]   parameter reorder: {paramStopwatch
                            .Elapsed
                            .TotalSeconds:F2}s ({paramRewrites
                            .Count} files rewritten)");
            }

            // csf never rewrites a file whose bytes do not decode (SourceFileReader), so a
            // reorder that reaches one is not made at all. Checked before the fold below,
            // so the published model stays the files as they are.
            if (UndecodableRewrite(
                    paramRewrites) is { } undecodableRewrite)
            {
                return new WorkspaceReorderAnalysis(
                    undecodableRewrite,
                    workspaceModel,
                    EmptyRewrites,
                    []);
            }

            // #283: publish the POST-reorder workspace. The reorder rewrote declarations in some
            // files and call sites in others; the per-file semantic bind swaps ONLY the file under
            // format into the published compilation, so publishing the pre-reorder model would bind
            // post-reorder call sites against stale sibling declarations — the broken-bind
            // compilation the redundant_null_forgiving strip-diff wrongly "proved" redundancy
            // against. Fold cost is
            // O(rewrites x TFM compilations containing them) — one incremental re-parse +
            // ReplaceSyntaxTree per (rewritten file, containing compilation), a one-off per run.
            var foldTimestamp
                = WorkspacePhaseTimers.Now();

            var postReorderModel
                = workspaceModel
                    .WithRewrittenFiles(
                        paramRewrites);

            WorkspacePhaseTimers
                .Add(
                    WorkspacePhase.PostReorderFold,
                    foldTimestamp);

            // Reported whenever a workspace loaded, reorder on or off: a project that did
            // not load soundly turns unused_private_member off for the whole run, which the
            // user otherwise never learns about when the reorder is config-disabled.
            return new WorkspaceReorderAnalysis(
                DegradationSummary(
                    workspaceModel,
                    parameterReorderEnabled),
                postReorderModel,
                paramRewrites,
                inactiveCodeWarnings);
        }
        catch (ReorderConflictException reorderConflictException)
        {
            return new WorkspaceReorderAnalysis(
                reorderConflictException.Message,
                workspaceModel,
                EmptyRewrites,
                []);
        }
    }

    // Why the reorder is skipped when a file it would rewrite does not decode (the first
    // such file in ordinal order), or null when every one decodes.
    private static string? UndecodableRewrite(
        IReadOnlyDictionary<string, string> paramRewrites)
    {
        foreach (var path in paramRewrites
                .Keys
                .Order(
                    StringComparer.Ordinal))
        {
            try
            {
                _
                    = SourceFileReader
                        .Read(
                            path);
            }
            catch (SourceEncodingException sourceEncodingException)
            {
                return $"parameter reorder skipped: {path} is {sourceEncodingException
                    .Message}, and csf leaves such a file as it is";
            }
        }

        return null;
    }

    // A concise human summary of any load degradation, or null when the whole workspace is
    // Sound. Surfaced by Program to stderr.
    // Which projects loaded Degraded/Failed and why, with what that costs this run: the
    // parameter reorder (when it is on) keeps to the fully sound set, and
    // unused_private_member removes nothing on a workspace that is not fully sound
    // (SemanticModelProvider.CurrentWorkspaceIsFullySound). Null when every project is Sound.
    private static string? DegradationSummary(
        WorkspaceModel model,
        bool parameterReorderEnabled)
    {
        var degraded
            = model
                .Outcomes
                .Where(outcome => outcome.Soundness != ProjectSoundness.Sound)
                .ToList();

        if (degraded.Count == 0)
        {
            return null;
        }

        var names
            = string
                .Join(
                    ", ",
                    degraded
                        .Select(
                            outcome =>
                                $"{Path
                                    .GetFileNameWithoutExtension(
                                        outcome
                                            .Project
                                            .ProjectFilePath)} ({outcome
                                    .Detail})"));

        var consequences
            = parameterReorderEnabled
                ? "reorder limited to the sound set, unused_private_member off"
                : "unused_private_member off";

        return $"{degraded
            .Count} project(s) degraded/failed; {consequences}: {names}";
    }

    private static LoadedWorkspace Load(
        IWorkspaceLoader loader,
        IReadOnlyList<string> scope)
    {
        var loadStopwatch
            = PhaseTimingsRequested()
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var loadedWorkspace
            = loader
                .Load(
                    scope);

        if (loadStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   project loader: {loadStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({loadedWorkspace.LoadResult.Model?.Compilations.Count ?? 0} (project, TFM) compilations)");
        }

        return loadedWorkspace;
    }

    private static bool PhaseTimingsRequested()
        => string
            .Equals(
                Environment
                    .GetEnvironmentVariable(
                        "CSF_PHASE_TIMINGS"),
                "1",
                StringComparison.Ordinal);

    // Runs the member reorder over the formatting scope, on top of any parameter
    // rewrite, and returns the scope files whose final text differs from disk. When
    // member reorder is config-disabled for the run the reorder is skipped, so only
    // a parameter rewrite (if any) survives into the in-scope set.
    private static Dictionary<string, string> MemberReorderInScope(
        bool memberReorderEnabled,
        Dictionary<string, string> originalText,
        IReadOnlyDictionary<string, string> paramRewrites,
        IReadOnlyList<string> scope,
        WorkspaceModel? workspaceModel)
    {
        var memberInputs
            = scope
                .Where(
                    originalText.ContainsKey)
                .Select(
                    file =>
                        new WholeSetMemberReorder.FileText(
                            file,
                            ScopeInput(
                                file,
                                originalText,
                                paramRewrites)))
                .ToList();

        var afterMembers
            = memberReorderEnabled
                ? WholeSetMemberReorder
                    .Run(
                        memberInputs,
                        workspaceModel is null
                            ? null
                            : new InitializerProofs(
                                workspaceModel))
                : memberInputs;

        Dictionary<string, string> inScope
            = new(
                StringComparer.Ordinal);

        foreach (WholeSetMemberReorder.FileText fileText in afterMembers)
        {
            if (!string
                .Equals(
                    fileText.Source,
                    originalText[fileText.Path],
                    StringComparison.Ordinal))
            {
                inScope[fileText.Path]
                    = fileText
                        .Source;
            }
        }

        return inScope;
    }

    private static string ScopeInput(
        string file,
        Dictionary<string, string> originalText,
        IReadOnlyDictionary<string, string> paramRewrites)
        => paramRewrites
            .TryGetValue(
                file,
                out string? rewritten)
            ? rewritten
            : originalText[file];

    /// <summary>The split outcome of the whole-set pre-passes.</summary>
    /// <param name="InScope">Formatting-scope files whose text the pre-pass changed.</param>
    /// <param name="OutOfScope">Out-of-scope caller files the reorder rewrote.</param>
    /// <param name="ReorderDisabledReason">
    /// Non-null when the parameter reorder was skipped for the whole run, or when a project
    /// loaded Degraded/Failed (the degradation summary, reported whether or not the reorder
    /// is enabled).
    /// </param>
    /// <param name="WorkspaceModel">
    /// The loaded workspace model, null only in true file-only mode (no enclosing project).
    /// The caller publishes this via <see cref="SemanticModelProvider.SetActiveWorkspace"/>
    /// after awaiting <see cref="RunAsync"/> so the value lives in the caller's
    /// AsyncLocal context (writes inside the awaited callee don't flow back).
    /// </param>
    /// <param name="DeadCandidateFiles">
    /// The file paths whose project compilation holds an <c>unused_private_member</c> removal
    /// candidate, computed ONCE here over the loaded compilations (non-null only when the workspace
    /// is fully Sound). The caller publishes it via
    /// <see cref="SemanticModelProvider.SetActiveWorkspace"/>; the rule short-circuits its
    /// whole-compilation work for any file absent from it. Null disables the optimization (the rule
    /// runs its full per-file path).
    /// </param>
    /// <param name="InactiveCodeWarnings">
    /// The calls in inactive <c>#if</c> code the reorder could not rewrite (#308), said on
    /// stderr by the run; kept with the result so a run that reuses it says them too.
    /// </param>
    /// <param name="Analyses">
    /// The warm session's cache the workspace came from, whose <see cref="WorkspaceAnalysisCache.CleanFiles"/>
    /// the per-file loop consults; null for a load of the run's own.
    /// </param>
    public sealed record PrePassResult(
        IReadOnlyDictionary<string, string> InScope,
        IReadOnlyDictionary<string, string> OutOfScope,
        string? ReorderDisabledReason,
        WorkspaceModel? WorkspaceModel,
        IReadOnlySet<string>? DeadCandidateFiles = null,
        IReadOnlyList<InactiveCodeWarning>? InactiveCodeWarnings = null,
        WorkspaceAnalysisCache? Analyses = null);
}
