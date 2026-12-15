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
/// run; <see cref="PrePassResult.ReorderDisabledReason"/> then carries any degradation
/// summary for reporting.
/// </para>
/// <para>
/// In-scope rewrites are handed to <see cref="FormatRunner"/> per file; the pre-pass
/// never writes them, so <c>--check</c> stays correct. Out-of-scope caller files are
/// returned separately for <see cref="Program"/> to write or, under <c>--check</c>,
/// to report.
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
        Csf.Io.FormatCache? formatCache = null)
    {
        var scope
            = files
                .Select(
                    Path.GetFullPath)
                .ToList();

        var (
            reorderDisabledReason,
            paramRewrites,
            workspaceModel,
            workspaceFingerprint)
            = ParameterReorder(
                parameterReorderEnabled,
                scope);

        var phaseTimings
            = string
                .Equals(
                    Environment
                        .GetEnvironmentVariable(
                            "CSF_PHASE_TIMINGS"),
                    "1",
                    StringComparison.Ordinal);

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

        // The types whose serialized member order a program can observe, found once over the
        // loaded compilations: both member reorder passes keep their serialized members in the
        // order written. Memoized on the model, so the daemon pays it once per session load.
        var serializedOrderStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var keptMemberOrderTypes
            = memberReorderEnabled
                ? SerializedTypeOrder
                    .For(
                        workspaceModel)
                : null;

        if (serializedOrderStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   serialized-order scan: {serializedOrderStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({keptMemberOrderTypes?.Count ?? 0} types keep their written order)");
        }

        var inScope
            = MemberReorderInScope(
                keptMemberOrderTypes,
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
            = string
                .Equals(
                    Environment
                        .GetEnvironmentVariable(
                            "CSF_PHASE_TIMINGS"),
                    "1",
                    StringComparison.Ordinal)
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var deadCandidateFiles
            = DeadCandidateFiles
                .For(
                    diskCache: formatCache,
                    diskCacheAnchorPath: scope.FirstOrDefault(),
                    workspaceFingerprint: workspaceFingerprint,
                    workspaceModel: workspaceModel);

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
            workspaceFingerprint,
            workspaceModel,
            deadCandidateFiles,
            keptMemberOrderTypes);
    }

    // Loads the workspace and runs the parameter reorder over the whole universe.
    // Returns the per-file rewrites (path -> text, changed files only), the reason
    // the reorder was skipped (if it was), and the loaded workspace model + its
    // fingerprint. The CALLER publishes the model via SemanticModelProvider in its
    // own AsyncLocal context — under the AsyncLocal refactor (#207 M1), writes
    // inside an awaited callee don't flow back to the awaiter, so publishing here
    // would be invisible to the caller's parallel format loop.
    private static (string? DisabledReason, IReadOnlyDictionary<string, string> Rewrites, WorkspaceModel? WorkspaceModel, string? WorkspaceFingerprint) ParameterReorder(
        bool parameterReorderEnabled,
        IReadOnlyList<string> scope)
    {
        var phaseTimings
            = string
                .Equals(
                    Environment
                        .GetEnvironmentVariable(
                            "CSF_PHASE_TIMINGS"),
                    "1",
                    StringComparison.Ordinal);

        var loadStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var loadResult
            = ProjectLoader
                .Load(
                    scope);

        if (loadStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   project loader: {loadStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({loadResult.Model?.Compilations.Count ?? 0} (project, TFM) compilations)");
        }

        if (loadResult
                .Model is null)
        {
            // True file-only mode: no project for the scope. No workspace model to publish;
            // per-file rules use the BCL fallback and reorder cannot run.
            return (
                null,
                EmptyRewrites,
                null,
                null);
        }

        // Compute the FINGERPRINT only when the workspace is fully Sound (every loaded
        // project is Sound, none Degraded/Failed). A future CrossFile rule running on a
        // degraded workspace then takes FormatRunner's refuse-to-cache branch — better
        // than caching with a fingerprint that omits the failed projects (#183).
        // The CALLER publishes the model + fingerprint via SemanticModelProvider in its
        // own AsyncLocal context (see method-level comment above).
        var fingerprintTimestamp
            = WorkspacePhaseTimers.Now();

        var workspaceFingerprint
            = loadResult
                .Model
                .IsFullySound
                ? WorkspaceFingerprint
                    .Compute(
                        loadResult
                            .Model
                            .AllFileEntries())
                : null;

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.Fingerprint,
                fingerprintTimestamp);

        var workspaceModel
            = loadResult
                .Model;

        var paramStopwatch
            = phaseTimings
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
                            loadResult.Model,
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
                return (
                    undecodableRewrite,
                    EmptyRewrites,
                    workspaceModel,
                    workspaceFingerprint);
            }

            // #308: the calls in inactive #if code that a reorder made here cannot rewrite.
            foreach (var warning in inactiveCodeWarnings)
            {
                Console
                    .Error
                    .WriteLine(
                        $"warning: {warning.Path}:{warning.Line}: {warning.Message}");
            }

            // #283: publish the POST-reorder workspace. The reorder rewrote declarations in some
            // files and call sites in others; the per-file semantic bind swaps ONLY the file under
            // format into the published compilation, so publishing the pre-reorder model would bind
            // post-reorder call sites against stale sibling declarations — the broken-bind
            // compilation the redundant_null_forgiving strip-diff wrongly "proved" redundancy
            // against. The fingerprint stays the PRE-reorder hash computed above: the reorder is a
            // pure function of the loaded workspace + config, so it keys the cache just as
            // deterministically without re-hashing every rewritten file. Fold cost is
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

            return (
                parameterReorderEnabled
                    ? DegradationSummary(
                        loadResult.Model)
                    : null,
                paramRewrites,
                postReorderModel,
                workspaceFingerprint);
        }
        catch (ReorderConflictException reorderConflictException)
        {
            return (
                reorderConflictException
                    .Message,
                EmptyRewrites,
                workspaceModel,
                workspaceFingerprint);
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
    private static string? DegradationSummary(
        WorkspaceModel model)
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

        return $"{degraded
            .Count} project(s) degraded/failed; reorder limited to the sound set: {names}";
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

    // Runs the member reorder over the formatting scope, on top of any parameter
    // rewrite, and returns the scope files whose final text differs from disk. When
    // member reorder is config-disabled for the run the reorder is skipped, so only
    // a parameter rewrite (if any) survives into the in-scope set.
    private static Dictionary<string, string> MemberReorderInScope(
        IReadOnlyDictionary<string, string>? keptMemberOrderTypes,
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
                                workspaceModel),
                        keptMemberOrderTypes)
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

    /// <summary>The split outcome of the whole-set pre-passes.</summary>
    /// <param name="InScope">Formatting-scope files whose text the pre-pass changed.</param>
    /// <param name="OutOfScope">Out-of-scope caller files the reorder rewrote.</param>
    /// <param name="ReorderDisabledReason">
    /// Non-null when the parameter reorder was skipped for the whole run.
    /// </param>
    /// <param name="WorkspaceFingerprint">
    /// The fingerprint of the loaded workspace, non-null only when the workspace is
    /// fully Sound. The caller publishes this via <see cref="SemanticModelProvider.SetActiveWorkspace"/>
    /// after awaiting <see cref="RunAsync"/> so the value lives in the caller's
    /// AsyncLocal context (writes inside the awaited callee don't flow back).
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
    /// is fully Sound, like <see cref="WorkspaceFingerprint"/>). The caller publishes it via
    /// <see cref="SemanticModelProvider.SetActiveWorkspace"/>; the rule short-circuits its
    /// whole-compilation work for any file absent from it. Null disables the optimization (the rule
    /// runs its full per-file path).
    /// </param>
    /// <param name="KeptMemberOrderTypes">
    /// The types whose serialized member order a program can observe
    /// (<see cref="SerializedTypeOrder"/>), keyed by <c>MemberOrderKey</c> with the reason, or
    /// null without a workspace or with member reorder off. The caller publishes it via
    /// <see cref="SemanticModelProvider.SetActiveWorkspace"/> so the per-file member reorder
    /// keeps the same types as the whole-set pass did.
    /// </param>
    public sealed record PrePassResult(
        IReadOnlyDictionary<string, string> InScope,
        IReadOnlyDictionary<string, string> OutOfScope,
        string? ReorderDisabledReason,
        string? WorkspaceFingerprint,
        WorkspaceModel? WorkspaceModel,
        IReadOnlySet<string>? DeadCandidateFiles = null,
        IReadOnlyDictionary<string, string>? KeptMemberOrderTypes = null);
}
