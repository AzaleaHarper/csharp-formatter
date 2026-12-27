using Csf.Domain;
using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// The whole-set pre-passes: the parameter reorder (<see cref="WholeSetParameterReorder"/>)
/// over every project of the enclosing solution, then the member reorder
/// (<see cref="WholeSetMemberReorder"/>) over the formatting scope, split into in-scope
/// rewrites for <see cref="FormatRunner"/> and the callers outside the scope the reorder had
/// to rewrite, which <see cref="Program"/> writes.
/// </summary>
/// <remarks>
/// <para>
/// The loaded <see cref="WorkspaceModel"/> covers every project that loaded, each with its
/// <see cref="ProjectSoundness"/>: the parameter reorder keeps to the fully sound projects,
/// the member reorder, which touches no call site, runs everywhere, and only a scope no
/// project encloses gives a null model. The caller, not the pre-pass, publishes the model to
/// <see cref="SemanticModelProvider"/>: a write to its AsyncLocal inside an awaited callee
/// does not reach the awaiter. The pre-pass writes nothing itself, so <c>--check</c> sees
/// its rewrites as changes.
/// </para>
/// <para>
/// The workspace-wide half (the plan, the universe rewrites, the fold, the summary and the
/// warnings) depends on the loaded model instance and the reorder setting alone; a warm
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
        ParameterReorderMode parameterReorder,
        IWorkspaceLoader? workspaceLoader = null)
    {
        var loader
            = workspaceLoader ?? ProjectWorkspaceLoader.Instance;

        var scope
            = files
                .Select(Path.GetFullPath)
                .ToList();

        var loadedWorkspace
            = Load(
                loader,
                scope);

        // The workspace-wide half: kept by a warm session per model instance and reorder
        // setting, so a run over an unchanged workspace, whatever its scope, plans nothing.
        var analysis
            = ReorderAnalysis(
                loadedWorkspace,
                parameterReorder);

        var paramRewrites
            = analysis?.Rewrites ?? EmptyRewrites;

        var workspaceModel
            = analysis?.Model;

        var inactiveCodeWarnings
            = analysis?.Warnings ?? [];

        var phaseTimings
            = PhaseTimingsRequested();

        var readStopwatch
            = phaseTimings
            ? System.Diagnostics.Stopwatch.StartNew()
            : null;

        var originalText
            = await ReadOriginalsAsync(scope);

        if (readStopwatch is not null)
        {
            Console.Error
                .WriteLine(
                    $"[phase]   read originals: {readStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({scope.Count} files)");
        }

        var memberReorderStopwatch
            = phaseTimings
            ? System.Diagnostics.Stopwatch.StartNew()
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
            Console.Error
                .WriteLine(
                    $"[phase]   member-reorder scan: {memberReorderStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s");
        }

        var outOfScope
            = RewritesByScope(
                inScope: false,
                paramRewrites,
                scope);

        var deadCandidateStopwatch
            = phaseTimings
            ? System.Diagnostics.Stopwatch.StartNew()
            : null;

        var deadCandidateFiles
            = DeadCandidateFiles.For(workspaceModel);

        if (deadCandidateStopwatch is not null)
        {
            Console.Error
                .WriteLine(
                    $"[phase]   dead-candidate analysis: {deadCandidateStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({deadCandidateFiles?.Count ?? 0} candidate files)");
        }

        // Sub-phase detail for the [phase] lines above (loader thread-time sums,
        // pre-pass wall stages). No-op unless CSF_PHASE_TIMINGS=1.
        WorkspacePhaseTimers.Report(Console.Error);

        return new PrePassResult(
            inScope,
            outOfScope,
            analysis?.DisabledReason,
            workspaceModel,
            deadCandidateFiles,
            inactiveCodeWarnings,
            loadedWorkspace.Analyses)
        {
            InScopeParameterReorder
                = RewritesByScope(
                    inScope: true,
                    paramRewrites,
                    scope),
            KeptForOutsideCallers
                = analysis?.KeptForOutsideCallers ?? 0,
            KeptForViews
                = analysis?.KeptForViews ?? [],
        };
    }

    private static async Task<Dictionary<string, string>> ReadOriginalsAsync(
        IReadOnlyList<string> scope)
    {
        Dictionary<string, string> originalText
            = new(StringComparer.Ordinal);

        foreach (string file in scope)
        {
            try
            {
                var sourceFile
                    = await SourceFileReader.ReadAsync(file);

                originalText[file]
                    = sourceFile.Text;
            }
            catch (SourceEncodingException)
            {
                // Left out: FormatRunner reports the file and leaves it as it is, so no
                // reorder may change it either.
            }
        }

        return originalText;
    }

    // The parameter reorder's rewrites on one side of the formatting scope: of the files in
    // it, or of the callers outside it, which the reorder had to rewrite to keep the code
    // compiling.
    private static Dictionary<string, string> RewritesByScope(
        bool inScope,
        IReadOnlyDictionary<string, string> paramRewrites,
        IReadOnlyList<string> scope)
    {
        HashSet<string> scopeSet
            = new(
                scope,
                StringComparer.Ordinal);

        Dictionary<string, string> rewrites
            = new(StringComparer.Ordinal);

        foreach (var (path, text) in paramRewrites)
        {
            if (scopeSet.Contains(path)
                == inScope)
            {
                rewrites[path]
                    = text;
            }
        }

        return rewrites;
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
            = workspaceLoader ?? ProjectWorkspaceLoader.Instance;

        var fullPath
            = Path.GetFullPath(path);

        List<string> scope
            =
            [
                fullPath,
            ];

        var analysis
            = ReorderAnalysis(
                Load(
                    loader,
                    scope),
                ParameterReorderMode.Off);

        var workspaceModel
            = analysis?.Model;

        Dictionary<string, string> originalText
            = new(StringComparer.Ordinal)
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
            analysis?.DisabledReason,
            workspaceModel);
    }

    // The workspace-wide half of the pre-pass over the loaded model: the session's kept
    // analysis when it has one for this model instance and setting, else computed and kept
    // (a load of the run's own has no cache). Null in true file-only mode: no project for
    // the scope, so no workspace model to publish; per-file rules use the BCL fallback and
    // the reorder cannot run.
    private static WorkspaceReorderAnalysis? ReorderAnalysis(
        LoadedWorkspace loadedWorkspace,
        ParameterReorderMode parameterReorder)
    {
        if (loadedWorkspace
            .LoadResult
            .Model is not { } loadedModel)
        {
            return null;
        }

        var analyses
            = loadedWorkspace.Analyses;

        if (analyses?.ReorderAnalysisOf(
            loadedModel,
            parameterReorder) is { } keptAnalysis)
        {
            RunConsole.DaemonError
                .WriteLine("csf daemon: pre-pass reused");

            if (PhaseTimingsRequested())
            {
                Console.Error
                    .WriteLine(
                        $"[phase]   parameter reorder: 0.00s ({keptAnalysis
                            .Rewrites
                            .Count} files rewritten; analysis reused)");
            }

            return keptAnalysis;
        }

        var analysisStopwatch
            = System.Diagnostics.Stopwatch.StartNew();

        var analysis
            = ParameterReorder(
                analyses,
                parameterReorder,
                loadedModel);

        if (analyses is not null)
        {
            analyses.KeepReorderAnalysis(
                analysis,
                loadedModel,
                parameterReorder);

            // The daemon's log says what each run planned: the whole workspace after a load,
            // the rebuilt cone after a refresh.
            RunConsole.DaemonError
                .WriteLine(
                    parameterReorder != ParameterReorderMode.Off
                        ? $"csf daemon: pre-pass planned {analyses.LastPlannedCompilationCount} compilation(s), {analyses.LastReusedCompilationCount} reused, {analysisStopwatch
                            .Elapsed
                            .TotalSeconds:F1}s"
                        : "csf daemon: pre-pass kept (reorder_parameters off)");
        }

        return analysis;
    }

    // The parameter reorder over the whole loaded workspace: the changed files' text, why the
    // reorder was skipped when it was, the model for the caller to publish, and the reorder's
    // warnings.
    private static WorkspaceReorderAnalysis ParameterReorder(
        WorkspaceAnalysisCache? analyses,
        ParameterReorderMode parameterReorder,
        WorkspaceModel workspaceModel)
    {
        var paramStopwatch
            = PhaseTimingsRequested()
            ? System.Diagnostics.Stopwatch.StartNew()
            : null;

        try
        {
            // Only the reorder is gated: the per-file semantic rules want the model whether or
            // not the reorder runs.
            List<InactiveCodeWarning> inactiveCodeWarnings
                = new();

            // Under `internal`, the run keeps the signatures code outside the repository can
            // call and counts them here.
            var outsideCallerHold
                = parameterReorder == ParameterReorderMode.Internal
                ? new OutsideCallerHold()
                : null;

            List<KeptForView> keptForViews
                = new();

            var paramRewrites
                = parameterReorder != ParameterReorderMode.Off
                ? WholeSetParameterReorder.Run(
                    workspaceModel,
                    analyses,
                    keptForViews,
                    outsideCallerHold,
                    inactiveCodeWarnings)
                : EmptyRewrites;

            if (paramStopwatch is not null)
            {
                Console.Error
                    .WriteLine(
                        $"[phase]   parameter reorder: {paramStopwatch
                            .Elapsed
                            .TotalSeconds:F2}s ({paramRewrites.Count} files rewritten)");
            }

            // csf never rewrites a file whose bytes do not decode (SourceFileReader), so a
            // reorder that reaches one is not made at all. Checked before the fold below,
            // so the published model stays the files as they are.
            if (UndecodableRewrite(paramRewrites) is { } undecodableRewrite)
            {
                return new WorkspaceReorderAnalysis(
                    undecodableRewrite,
                    workspaceModel,
                    EmptyRewrites,
                    []);
            }

            // The published workspace is the one after the reorder: the per-file bind swaps only
            // the file under format into the published compilation, so a pre-reorder model would
            // bind that file's rewritten call sites against its siblings' old declarations, and
            // a removal rule would prove redundancy against a broken bind.
            var foldTimestamp
                = WorkspacePhaseTimers.Now();

            var postReorderModel
                = workspaceModel.WithRewrittenFiles(paramRewrites);

            WorkspacePhaseTimers.Add(
                WorkspacePhase.PostReorderFold,
                foldTimestamp);

            // Reported whenever a workspace loaded, reorder on or off: a project that did
            // not load soundly turns unused_private_member off for the whole run, which the
            // user otherwise never learns about when the reorder is config-disabled.
            return new WorkspaceReorderAnalysis(
                DegradationSummary(
                    workspaceModel,
                    parameterReorder != ParameterReorderMode.Off),
                postReorderModel,
                paramRewrites,
                inactiveCodeWarnings)
            {
                KeptForOutsideCallers
                    = outsideCallerHold
                        ?.KeptFamilyKeys
                        .Count
                    ?? 0,
                KeptForViews = keptForViews,
            };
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
            .Order(StringComparer.Ordinal))
        {
            try
            {
                _
                    = SourceFileReader.Read(path);
            }
            catch (SourceEncodingException sourceEncodingException)
            {
                return $"parameter reorder skipped: {path} is {sourceEncodingException.Message}, and csf leaves such a file as it is";
            }
        }

        return null;
    }

    // Which projects loaded degraded or failed and why, with what that costs this run: the
    // parameter reorder keeps to the fully sound set, and unused_private_member removes
    // nothing on a workspace that is not fully sound. Null when every project is sound.
    private static string? DegradationSummary(
        WorkspaceModel model,
        bool parameterReorderEnabled)
    {
        var degraded
            = model
                .Outcomes
                .Where(
                    outcome => outcome.Soundness != ProjectSoundness.Sound)
                .ToList();

        if (degraded.Count == 0)
        {
            return null;
        }

        var names
            = string.Join(
                ", ",
                degraded.Select(
                    outcome => $"{Path.GetFileNameWithoutExtension(
                        outcome
                            .Project
                            .ProjectFilePath)} ({outcome.Detail})"));

        var consequences
            = parameterReorderEnabled
            ? "reorder limited to the sound set, unused_private_member off"
            : "unused_private_member off";

        return $"{degraded.Count} project(s) degraded/failed; {consequences}: {names}";
    }

    private static LoadedWorkspace Load(
        IWorkspaceLoader loader,
        IReadOnlyList<string> scope)
    {
        var loadStopwatch
            = PhaseTimingsRequested()
            ? System.Diagnostics.Stopwatch.StartNew()
            : null;

        var loadedWorkspace
            = loader.Load(scope);

        if (loadStopwatch is not null)
        {
            Console.Error
                .WriteLine(
                    $"[phase]   project loader: {loadStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({loadedWorkspace.LoadResult.Model?.Compilations.Count ?? 0} (project, TFM) compilations)");
        }

        return loadedWorkspace;
    }

    private static bool PhaseTimingsRequested()
        => string.Equals(
            Environment.GetEnvironmentVariable("CSF_PHASE_TIMINGS"),
            "1",
            StringComparison.Ordinal);

    // The member reorder over the formatting scope, on top of any parameter rewrite: the
    // scope files whose final text differs from disk.
    private static Dictionary<string, string> MemberReorderInScope(
        bool memberReorderEnabled,
        Dictionary<string, string> originalText,
        IReadOnlyDictionary<string, string> paramRewrites,
        IReadOnlyList<string> scope,
        WorkspaceModel? workspaceModel)
    {
        var memberInputs
            = scope
                .Where(originalText.ContainsKey)
                .Select(
                    file => new WholeSetMemberReorder.FileText(
                        file,
                        ScopeInput(
                            file,
                            originalText,
                            paramRewrites)))
                .ToList();

        var afterMembers
            = memberReorderEnabled
            ? WholeSetMemberReorder.Run(
                memberInputs,
                workspaceModel is null
                    ? null
                    : new InitializerProofs(workspaceModel))
                .Zip(
                    memberInputs,
                    OrderedOrAsItWas)
            : memberInputs;

        Dictionary<string, string> inScope
            = new(StringComparer.Ordinal);

        foreach (WholeSetMemberReorder.FileText fileText in afterMembers)
        {
            if (!string.Equals(
                fileText.Source,
                originalText[fileText.Path],
                StringComparison.Ordinal))
            {
                inScope[fileText.Path]
                    = fileText.Source;
            }
        }

        return inScope;
    }

    private static string ScopeInput(
        string file,
        Dictionary<string, string> originalText,
        IReadOnlyDictionary<string, string> paramRewrites)
        => paramRewrites.TryGetValue(
            file,
            out string? rewritten)
        ? rewritten
        : originalText[file];

    // The new order was made with no symbols defined. Where it takes a member out of an `#if`
    // branch, or a brace away from the one a branch opens, the file keeps the order it has.
    private static WholeSetMemberReorder.FileText OrderedOrAsItWas(
        WholeSetMemberReorder.FileText ordered,
        WholeSetMemberReorder.FileText asItWas)
        => ReferenceEquals(
            ordered,
            asItWas)
        || ordered.Source == asItWas.Source
        || BranchCheck.KeepsEveryBranch(
            ordered.Source,
            asItWas.Source)
        ? ordered
        : asItWas;

    /// <summary>The split outcome of the whole-set pre-passes.</summary>
    /// <param name="InScope">Formatting-scope files whose text the pre-pass changed.</param>
    /// <param name="OutOfScope">Out-of-scope caller files the reorder rewrote.</param>
    /// <param name="ReorderDisabledReason">
    /// Why the parameter reorder was skipped, or the degradation summary when a project loaded
    /// degraded or failed, reported whether or not the reorder is on.
    /// </param>
    /// <param name="WorkspaceModel">
    /// The loaded workspace, null when no project encloses the scope; the caller publishes it
    /// through <see cref="SemanticModelProvider.SetActiveWorkspace"/>.
    /// </param>
    /// <param name="DeadCandidateFiles">
    /// <see cref="Csf.Cli.DeadCandidateFiles"/> for the workspace, published with it; null when
    /// the workspace is not fully sound.
    /// </param>
    /// <param name="InactiveCodeWarnings">
    /// The calls in inactive <c>#if</c> code the reorder could not rewrite, for the run to
    /// say: kept with the result, so a run that reuses it says them too.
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
        WorkspaceAnalysisCache? Analyses = null)
    {
        /// <summary>
        /// The formatting-scope files the parameter reorder rewrote, each with that reorder's
        /// text alone, without the member reorder: what such a file must hold to match the
        /// callers the reorder rewrote in other files, whatever becomes of its formatting
        /// (<see cref="FormatRunner.FormatAsync"/> writes it into a file it refuses).
        /// </summary>
        public IReadOnlyDictionary<string, string>
            InScopeParameterReorder { get; init; }
                = EmptyRewrites;

        /// <summary>
        /// How many signatures <c>csf_reorder_parameters = internal</c> kept as written
        /// (<see cref="WorkspaceReorderAnalysis.KeptForOutsideCallers"/>), for the run to say.
        /// </summary>
        public int KeptForOutsideCallers { get; init; }

        /// <summary>The signatures the reorder kept because a Razor view may call them.</summary>
        public IReadOnlyList<KeptForView> KeptForViews { get; init; }
            = [];
    }
}
