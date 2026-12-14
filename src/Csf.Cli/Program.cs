using Csf.Daemon;
using Csf.Daemon.Transport;
using Csf.Io;
using Csf.Workspace;

namespace Csf.Cli;

internal static class Program
{
    private const string Version
        = "0.0.1";

    private static readonly ParameterReorderPrePass.PrePassResult
        EmptyPrePassResult
            = new(
                InScope: new Dictionary<string, string>(),
                OutOfScope: new Dictionary<string, string>(),
                ReorderDisabledReason: null,
                WorkspaceFingerprint: null,
                WorkspaceModel: null);

    public static async Task<int> Main(
        string[] args)
    {
        CommandLineOptions commandLineOptions;

        try
        {
            commandLineOptions
                = CommandLineOptions
                    .Parse(
                        args);
        }
        catch (ArgumentException ex)
        {
            await Console
                .Error
                .WriteLineAsync(
                    ex.Message);

            return 3;
        }

        if (commandLineOptions.ShowHelp)
        {
            Console
                .WriteLine(
                    CommandLineOptions.HelpText);

            return 0;
        }

        if (commandLineOptions.ShowVersion)
        {
            Console
                .WriteLine(
                    Version);

            return 0;
        }

        // --status is a daemon-mode flag (parser enforces this), so it lives in
        // the DaemonServer branch — but it must short-circuit BEFORE
        // RunDaemonServerAsync, which would otherwise bind the socket itself.
        // DaemonStatusCommand is the CLIENT that talks to a running daemon, not
        // the server.
        if (commandLineOptions
                .DaemonServer
            && commandLineOptions
                .DaemonStatus)
        {
            return await DaemonStatusCommand
                .RunAsync(
                    cancellationToken: CancellationToken.None,
                    emitJson: commandLineOptions.EmitJson);
        }

        // --stop is a daemon-mode flag (parser enforces this) and, like --status,
        // must short-circuit BEFORE RunDaemonServerAsync — DaemonStopCommand is the
        // CLIENT that takes down a RUNNING daemon, not the server. It never
        // auto-spawns: stopping an absent daemon is a no-op (exit 0).
        if (commandLineOptions
                .DaemonServer
            && commandLineOptions
                .DaemonStop)
        {
            return await DaemonStopCommand
                .RunAsync(
                    CancellationToken.None);
        }

        if (commandLineOptions
                .DaemonAddWorkspace is { } addRoot)
        {
            return await DaemonAdminCommand
                .AddWorkspaceAsync(
                    commandLineOptions.EmitJson,
                    addRoot,
                    CancellationToken.None);
        }

        if (commandLineOptions
                .DaemonRemoveWorkspace is { } removeRoot)
        {
            return await DaemonAdminCommand
                .RemoveWorkspaceAsync(
                    commandLineOptions.EmitJson,
                    removeRoot,
                    CancellationToken.None);
        }

        if (commandLineOptions.ShowTui)
        {
            return await DaemonTuiCommand
                .RunAsync(
                    CancellationToken.None);
        }

        if (commandLineOptions.DaemonServer)
        {
            return await RunDaemonServerAsync(
                commandLineOptions);
        }

        if (commandLineOptions.ClearCache)
        {
            foreach (var path in commandLineOptions
                    .Paths)
            {
                Csf
                    .Io
                    .FormatCache
                    .Clear(
                        path);
            }

            return 0;
        }

        List<string> files;

        try
        {
            files
                = FileDiscovery
                    .Discover(
                        commandLineOptions.Paths,
                        warning =>
                            Console
                                .Error
                                .WriteLine(
                                    warning))
                    .ToList();
        }
        catch (Exception ex)
        {
            await Console
                .Error
                .WriteLineAsync(
                    ex.Message);

            return 3;
        }

        if (files.Count == 0)
        {
            await Console
                .Error
                .WriteLineAsync(
                    "no files found");

            return 0;
        }

        if (ShouldUseDaemon(commandLineOptions))
        {
            return await RunDaemonClientAsync(
                commandLineOptions,
                files);
        }

        return await RunInProcessAsync(
            commandLineOptions,
            files);
    }

    // -------------------------------------------------------------------------
    // Daemon: server + client
    // -------------------------------------------------------------------------
    /// <summary>
    /// Runs the daemon server (the <c>csf daemon [--workspace root]...</c> subcommand).
    /// Binds the shared <see cref="GlobalSocketPath"/> and serves format requests for
    /// any workspace via per-request routing (#207 M1). Repeatable <c>--workspace</c>
    /// flags eagerly pre-warm the named workspaces into the
    /// <see cref="WorkspaceSessionPool"/>; their workspace state actually loads on the
    /// first format request that touches each pre-warmed root (lazy
    /// <see cref="WorkspaceSession.Snapshot"/> inside the format delegate).
    /// </summary>
    private static async Task<int> RunDaemonServerAsync(
        CommandLineOptions commandLineOptions)
    {
        // OS-appropriate endpoint identity (Unix socket path / Windows pipe name) and
        // the matching transport, both selected by OperatingSystem.IsWindows().
        var globalSocketPath
            = GlobalEndpoint.Current;

        await Console
            .Error
            .WriteLineAsync(
                $"csf daemon: socket={globalSocketPath}");

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: commandLineOptions.MaxSessions,
                onEvict: WriteEvictionToStderr,
                sessionIdle: ResolvePoolSessionIdle(
                    commandLineOptions.SessionIdle));

        foreach (var root in commandLineOptions
                .WorkspaceRoots)
        {
            var absoluteRoot
                = Path
                    .GetFullPath(
                        root);

            using var workspaceSessionLease
                = workspaceSessionPool
                    .Acquire(
                        absoluteRoot);

            await Console
                .Error
                .WriteLineAsync(
                    $"csf daemon: prewarm={absoluteRoot}");
        }

        VerifyStats verifyStats
            = new();

        VerifyLog verifyLog
            = new(
                VerifyLog.DefaultPath());

        var verifyEnabled
            = commandLineOptions.VerifyRate > 0;

        var formatDelegate
            = verifyEnabled
                ? DaemonFormatter
                    .MultiWorkspaceWarmWithVerify(
                        pool: workspaceSessionPool,
                        verifyLog: verifyLog,
                        verifyRate: commandLineOptions.VerifyRate,
                        verifyStats: verifyStats)
                : DaemonFormatter
                    .MultiWorkspaceWarm(
                        workspaceSessionPool);

        using DaemonServer daemonServer
            = new(
                formatDelegate: formatDelegate,
                globalSocketPath: globalSocketPath,
                identity: FormatBuildIdentity
                    .Current
                    .ToString(),
                idleTimeout: commandLineOptions.IdleTimeout,
                sessionAddEager: workspaceRoot =>
                    {
                        var workspaceSnapshot
                            = workspaceSessionPool
                                .AddEagerly(
                                    workspaceRoot);

                        return new WorkspaceSessionInfo(
                            LastAcquiredAt: null,
                            LeaseCount: 0,
                            LoadedAt: workspaceSnapshot
                                .LoadedAt
                                .ToString(
                                    "o"),
                            MarkedForEviction: false,
                            TrackedFileCount: workspaceSnapshot.TrackedFileCount,
                            WorkspaceRoot: workspaceRoot);
                    },
                sessionInfo: () => workspaceSessionPool.Snapshot(),
                sessionInvalidate: workspaceSessionPool.InvalidateAll,
                sessionInvalidateOne: workspaceSessionPool.Invalidate,
                sessionList: () =>
                    workspaceSessionPool
                        .SnapshotSessions()
                        .Select(
                            WorkspaceSessionSnapshotToInfo)
                        .ToList(),
                sessionRemove: workspaceSessionPool.Remove,
                transportFactory: DaemonTransport.Default,
                verifyInfo: verifyEnabled
                    ? () => (verifyStats.Sampled, verifyStats.Mismatches)
                    : null);

        if (verifyEnabled)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf daemon: verify-rate={commandLineOptions
                        .VerifyRate}");
        }

        using CancellationTokenSource cancellationTokenSource
            = new();

        Console.CancelKeyPress
            += (_, e) =>
                {
                    e
                        .Cancel
                        = true;

                    cancellationTokenSource
                        .Cancel();
                };

        await daemonServer
            .RunAsync(
                cancellationTokenSource.Token);

        return 0;
    }

    // The pool's onEvict callback (#207 M2 slice 7): one stderr line per LRU eviction
    // gives operators a visible trail of which workspaces were dropped, when they were
    // first loaded, and why — without forcing a separate logging dependency.
    private static void WriteEvictionToStderr(
        EvictionEvent evictionEvent)
        => Console
            .Error
            .WriteLine(
                $"csf daemon: evicted "
                    + $"workspace={evictionEvent.WorkspaceRoot} "
                    + $"loadedAt={evictionEvent.LoadedAt} "
                    + $"reason={evictionEvent.Reason}");

    // Projection helper for the sessionList callback (#207 M3 §2.2). Keeps the
    // pool-internal WorkspaceSessionSnapshot from leaking into the wire protocol;
    // WorkspaceSessionInfo is the public-facing protocol record.
    private static WorkspaceSessionInfo WorkspaceSessionSnapshotToInfo(
        WorkspaceSessionSnapshot workspaceSessionSnapshot)
        => new(
            LastAcquiredAt: workspaceSessionSnapshot
                .LastAcquiredAt
                .ToString(
                    "o"),
            LeaseCount: workspaceSessionSnapshot.LeaseCount,
            LoadedAt: workspaceSessionSnapshot.LoadedAt,
            MarkedForEviction: workspaceSessionSnapshot.MarkedForEviction,
            TrackedFileCount: workspaceSessionSnapshot.TrackedFileCount,
            WorkspaceRoot: workspaceSessionSnapshot.WorkspaceRoot);

    /// <summary>
    /// Runs the daemon client path — now the DEFAULT for <c>csf &lt;path&gt;</c>
    /// (the in-process formatter survives only as the <c>--no-daemon</c> opt-out).
    /// Auto-spawns the immortal daemon when none is running (no <c>--idle-timeout</c>:
    /// the daemon lives until <c>csf daemon --stop</c>, a version-mismatch restart, or
    /// a kill), then sends a format request per file with <c>Workspace: null</c> — the
    /// daemon walks up from each path to discover the workspace (#207 M1).
    /// <para>
    /// Resilient fallback: if the daemon cannot be reached and a spawn fails (sandbox,
    /// permission), a single stderr warning is emitted and formatting falls back to
    /// <see cref="RunInProcessAsync"/> — never silent, never a hard failure.
    /// </para>
    /// </summary>
    private static async Task<int> RunDaemonClientAsync(
        CommandLineOptions commandLineOptions,
        List<string> files)
    {
        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn
                    .TryConnectOrSpawnAsync(
                        DaemonAutoSpawn.ResolveSelfExecutablePath());
        }
        catch (InvalidOperationException invalidOperationException)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon unavailable ({invalidOperationException
                        .Message}); formatting in-process");

            return await RunInProcessAsync(
                commandLineOptions,
                files);
        }

        var changedCount
            = 0;

        var erroredCount
            = 0;

        // Pipeline the per-file round-trips: each SendAsync opens its OWN fresh
        // `using Socket` connection (DaemonClient.ConnectAndSendAsync), so concurrent
        // sends are independent connections — the daemon accepts them in parallel and
        // the Phase-4 RW lock allows concurrent same-workspace reads. Mirrors
        // RunInProcessAsync's parallel loop (same MaxDegreeOfParallelism =
        // Environment.ProcessorCount) so the daemon path is no longer serialized into
        // hundreds of sequential round-trips on many-file repos. changedCount/erroredCount
        // accumulate via Interlocked.Increment for thread safety; ApplyDaemonResultAsync
        // writes distinct files (safe), and stderr error writes may cosmetically interleave.
        await Parallel
            .ForEachAsync(
                files,
                new ParallelOptions
                {
                    CancellationToken = CancellationToken.None,
                    MaxDegreeOfParallelism = Environment.ProcessorCount,
                },
                async (file, ct) =>
                    {
                        var absolutePath
                            = Path
                                .GetFullPath(
                                    file);

                        DaemonRequest daemonRequest
                            = new(
                                Check: commandLineOptions.CheckOnly,
                                Op: DaemonOp.Format,
                                Path: absolutePath,
                                Workspace: null);

                        var daemonResponse
                            = await daemonClient
                                .SendAsync(
                                    daemonRequest,
                                    ct);

                        switch (daemonResponse.Status)
                        {
                            case DaemonStatus.Changed:
                            {
                                Interlocked
                                    .Increment(
                                        ref changedCount);

                                await ApplyDaemonResultAsync(
                                    absolutePath,
                                    commandLineOptions.CheckOnly,
                                    daemonResponse);

                                break;
                            }
                            case DaemonStatus.Errored:
                            {
                                Interlocked
                                    .Increment(
                                        ref erroredCount);

                                await Console
                                    .Error
                                    .WriteLineAsync(
                                        $"error: {absolutePath}: {daemonResponse
                                            .Error}",
                                        ct);

                                break;
                            }
                            case DaemonStatus.NoChange:
                            {
                                // Silent in non-verbose mode.
                                break;
                            }
                        }
                    });

        if (erroredCount > 0)
        {
            return 2;
        }

        if (CheckModeFoundChanges(changedCount, commandLineOptions.CheckOnly))
        {
            return 1;
        }

        return 0;
    }

    private static async Task ApplyDaemonResultAsync(
        string absolutePath,
        bool checkOnly,
        DaemonResponse daemonResponse)
    {
        if (checkOnly)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"would format: {absolutePath}");

            return;
        }

        if (daemonResponse
                .Text is null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"error: {absolutePath}: daemon returned changed status but no text");

            return;
        }

        await WriteDaemonTextAsync(
            absolutePath,
            daemonResponse);

        Console
            .WriteLine(
                $"formatted: {absolutePath}");
    }

    private static async Task WriteDaemonTextAsync(
        string absolutePath,
        DaemonResponse daemonResponse)
    {
        if (DaemonUsesDefaultSerialization(daemonResponse))
        {
            await SourceFileWriter
                .WriteAsync(
                    absolutePath,
                    daemonResponse
                        .Text!);

            return;
        }

        await SourceFileWriter
            .WriteFinalizedAsync(
                finalizedText: daemonResponse
                    .Text!,
                path: absolutePath,
                utf8Bom: daemonResponse.Utf8Bom == true);
    }

    // Mirrors FormatRunner.UsesDefaultSerialization + WriteFinalized but driven by the
    // whitespace metadata the daemon carried in DaemonResponse instead of a local
    // WhitespaceOptions — the daemon resolved the .editorconfig; the client trusts it.
    private static bool DaemonUsesDefaultSerialization(
        DaemonResponse daemonResponse)
        => daemonResponse
            .EndOfLine is null
            && daemonResponse
                .InsertFinalNewline is null
                    or true
            && daemonResponse
                .Utf8Bom is null
                    or false;

    // The composition root for workspace idle eviction (slice 4 lifecycle): the parsed
    // SessionIdle (default 1h for an unspecified --session-idle) maps to the pool's
    // nullable idle. TimeSpan.Zero — produced only by the `--session-idle 0` escape
    // hatch — disables eviction (null), keeping a warm workspace immortal alongside the
    // daemon. Any positive duration is passed through. Extracted from the pool-ctor call
    // so the 1h-default-vs-disable mapping has a single tested seam.
    internal static TimeSpan? ResolvePoolSessionIdle(
        TimeSpan sessionIdle)
        => sessionIdle == TimeSpan.Zero
            ? null
            : sessionIdle;

    // -------------------------------------------------------------------------
    // In-process formatter (the --no-daemon path AND the daemon-unavailable
    // fallback). Owns the cache-identity setup, .editorconfig resolution, and the
    // parallel format loop. Extracted from Main so the two callers share it (DRY).
    // Internal so the fallback target can be exercised directly in tests without
    // standing up a daemon socket.
    // -------------------------------------------------------------------------
    internal static async Task<int> RunInProcessAsync(
        CommandLineOptions commandLineOptions,
        List<string> files)
    {
        // Namespace the format cache by the identity of every assembly that
        // shapes formatted output, so a change to any of them invalidates it.
        // (FormatCache's own MVID does not move when only Csf.Layout/Workspace
        // change under a deterministic build.) FormatBuildIdentity.Current is the
        // single source of truth for that identity — the daemon handshake advertises
        // the same value, so the two paths cannot drift.
        Csf
            .Io
            .FormatCache
            .UseBuildIdentity(
                FormatBuildIdentity.Current);

        // Resolve each file's .editorconfig config once for the whole run. A scope with
        // no .editorconfig yields a resolver that returns CsfOptions.Default for every
        // file, so the rewrite stays byte-identical to csf's unconfigured behavior.
        var csfConfigResolver
            = Csf
                .Workspace
                .CsfConfigResolver
                .ForScope(
                    files
                        .Select(
                            Path.GetFullPath)
                        .ToList());

        // Reorder is a RUN-level decision (spec § 5): a dimension is on only when EVERY
        // in-scope file leaves it enabled — if ANY file disables it, skip it for the whole
        // run (per-file partitioning is out of scope). For is memoized, so resolving each
        // file here also warms the cache the per-file format loop reuses.
        var memberReorderEnabled
            = files
                .All(
                    file =>
                        csfConfigResolver
                            .For(
                                Path
                                    .GetFullPath(
                                        file))
                            .ReorderMembers);

        var parameterReorderEnabled
            = files
                .All(
                    file =>
                        csfConfigResolver
                            .For(
                                Path
                                    .GetFullPath(
                                        file))
                            .ReorderParameters);

        // One FormatCache instance shared by the per-file runner and the pre-pass's
        // dead-candidate disk layer, so both anchor the same .csf-cache preparation.
        var formatCache
            = commandLineOptions
                .NoCache
                ? null
                : new Csf.Io.FormatCache();

        FormatRunner formatRunner
            = new(
                cache: formatCache,
                memberReorderEnabled: memberReorderEnabled,
                resolver: csfConfigResolver);

        var changedCount
            = 0;

        var erroredCount
            = 0;

        // Whole-set pre-pass (workspace mode only): loads the enclosing solution,
        // reorders parameters/members across the whole file set, and returns the
        // rewritten text split into in-scope files (fed to FormatRunner below) and
        // out-of-scope caller files (written/reported here).
        var phaseTimings
            = string
                .Equals(
                    Environment
                        .GetEnvironmentVariable(
                            "CSF_PHASE_TIMINGS"),
                    "1",
                    StringComparison.Ordinal);

        var prePassStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var prePassResult
            = commandLineOptions
                .UseWorkspace
                ? await ParameterReorderPrePass
                    .RunAsync(
                        files,
                        memberReorderEnabled,
                        parameterReorderEnabled,
                        formatCache)
                : EmptyPrePassResult;

        // Publish the workspace AFTER the await — under the AsyncLocal refactor (#207 M1),
        // writes inside an awaited callee don't flow back to the awaiter, so the caller
        // (this method) must publish in its OWN context so the parallel format loop's
        // Task.Run children inherit it. Pre-AsyncLocal, the pre-pass published this itself,
        // but that was process-global state which doesn't survive the AsyncLocal scoping.
        if (prePassResult
                .WorkspaceModel is not null)
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    prePassResult.WorkspaceModel,
                    prePassResult.WorkspaceFingerprint,
                    prePassResult.DeadCandidateFiles,
                    prePassResult.WorkspaceModel?.HasGeneratedTrees ?? false,
                    prePassResult.WorkspaceModel?.IsFullySound ?? false);
        }

        if (prePassStopwatch is not null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"[phase] pre-pass: {prePassStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s");
        }

        if (prePassResult
                .ReorderDisabledReason is not null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: {prePassResult
                        .ReorderDisabledReason}");
        }

        var reorderedSources
            = prePassResult
                .InScope;

        var perFileStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        await Parallel
            .ForEachAsync(
                files,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                },
                async (file, ct) =>
                    {
                        reorderedSources
                            .TryGetValue(
                                file,
                                out string? reorderedSource);

                        var formatResult
                            = await formatRunner
                                .FormatAsync(
                                    cancellationToken: ct,
                                    checkOnly: commandLineOptions.CheckOnly,
                                    path: file,
                                    presuppliedSource: reorderedSource,
                                    useWorkspace: commandLineOptions.UseWorkspace);

                        // Each switch arm is 2 statements (Interlocked.Increment + console write).
                        // Extracting the Increment into the helper is blocked by ref-across-await
                        // restrictions, and a lambda-based workaround hurts readability without gain.
                        switch (formatResult.Status)
                        {
                            case FormatStatus.Changed:
                            {
                                Interlocked
                                    .Increment(
                                        ref changedCount);

                                await ReportChangedAsync(
                                    commandLineOptions.CheckOnly,
                                    formatResult);

                                break;
                            }
                            case FormatStatus.Errored:
                            {
                                Interlocked
                                    .Increment(
                                        ref erroredCount);

                                await ReportErroredAsync(
                                    formatResult);

                                break;
                            }
                            case FormatStatus.NoChange:
                            {
                                // Silent in non-verbose mode.
                                break;
                            }
                        }

                        // Advisory naming warnings (spec § 4.12) surface for every
                        // non-errored file, regardless of whether it was reformatted.
                        await ReportWarningsAsync(
                            formatResult);
                    });

        if (perFileStopwatch is not null)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"[phase] per-file format: {perFileStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s over {files
                        .Count} files");

            Csf
                .Domain
                .PerfTimers
                .Report(
                    Console.Error);
        }

        // The callers outside the formatting scope belong to the reorders already written
        // in scope, so they are written even when some file errored: a file the reorder
        // could not rewrite blocked every reorder it takes part in, so an error elsewhere
        // says nothing about these.
        var outOfScopeCount
            = await ApplyOutOfScopeRewritesAsync(
                commandLineOptions.CheckOnly,
                prePassResult.OutOfScope);

        if (erroredCount > 0)
        {
            return 2;
        }

        if (CheckModeFoundChanges(
            changedCount + outOfScopeCount,
            commandLineOptions.CheckOnly))
        {
            return 1;
        }

        return 0;
    }

    // 1b: extracted console-write bodies per rule 3.
    private static Task ReportChangedAsync(
        bool checkOnly,
        FormatResult result)
    {
        Console
            .WriteLine(
                $"{FormatActionVerb(
                    checkOnly)}: {result
                    .Path}");

        return Task.CompletedTask;
    }

    // 1a: extracted from inline ternary per rule 2.
    private static string FormatActionVerb(
        bool checkOnly)
        => checkOnly
            ? "would format"
            : "formatted";

    private static Task ReportErroredAsync(
        FormatResult result)
        => Console
            .Error
            .WriteLineAsync(
                $"error: {result
                    .Path}: {result
                    .ErrorMessage}");

    // 1d: non-fatal naming advisories (spec § 4.12) go to stderr, like errors,
    // so they never pollute the formatter's stdout output.
    private static async Task ReportWarningsAsync(
        FormatResult result)
    {
        foreach (string warning in result
                .Warnings)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"warning: {result
                        .Path}: {warning}");
        }
    }

    // Writes (or, under --check, reports) the out-of-scope caller files the reorder
    // had to rewrite. Returns the count, which feeds the --check exit code.
    private static async Task<int> ApplyOutOfScopeRewritesAsync(
        bool checkOnly,
        IReadOnlyDictionary<string, string> outOfScope)
    {
        foreach (var (path, text) in outOfScope)
        {
            await ApplyOutOfScopeRewriteAsync(
                checkOnly,
                path,
                text);
        }

        return outOfScope
            .Count;
    }

    private static async Task ApplyOutOfScopeRewriteAsync(
        bool checkOnly,
        string path,
        string text)
    {
        if (checkOnly)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"would rewrite caller: {path}");

            return;
        }

        // Verbatim, so the caller keeps its own line endings: the reorder edited only the
        // calls in it, and csf does not format a file outside the scope it was given.
        await Csf
            .Io
            .SourceFileWriter
            .WriteFinalizedAsync(
                text,
                path,
                utf8Bom: false);

        Console
            .WriteLine(
                $"rewrote caller: {path}");
    }

    // 1c: extracted exit-code condition per rule 2.
    private static bool CheckModeFoundChanges(
        int changedCount,
        bool checkOnly)
        => checkOnly
            && changedCount > 0;

    // The routing decision (spec § 1): the daemon is the default execution path;
    // formatting runs in-process only when the user opts out via --no-daemon (or
    // the CSF_NO_DAEMON env, which CommandLineOptions.Parse folds into NoDaemon).
    // Extracted per rule 2 so the branch reads as a sentence and the decision has
    // a single tested seam.
    internal static bool ShouldUseDaemon(
        CommandLineOptions commandLineOptions)
        => !commandLineOptions
            .NoDaemon;
}
