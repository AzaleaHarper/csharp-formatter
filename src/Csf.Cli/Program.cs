using System.Reflection;
using Csf.Daemon;
using Csf.Daemon.Transport;
using Csf.Workspace;

namespace Csf.Cli;

internal static class Program
{
    internal const string BusyFallbackMessage
        = "csf: the daemon is serving another run; formatting in this process";

    private static readonly ParameterReorderPrePass.PrePassResult
        EmptyPrePassResult
            = new(
                InScope: new Dictionary<string, string>(),
                OutOfScope: new Dictionary<string, string>(),
                ReorderDisabledReason: null,
                WorkspaceModel: null);

    // The informational version names the build: 0.0.1+<commit> when the build ran in a clone
    // (Csf.Cli.csproj, CsfSourceRevision), 0.0.1 otherwise. Audit DOC (2026-12-13): the constant
    // "0.0.1" told two builds apart from nothing.
    private static string Version
        => typeof(Program)
            .Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? "0.0.1";

    // The daemon's start line about its lifetime: how long without a run it stays up, or
    // that it stays up until stopped.
    internal static string DescribeIdleTimeout(
        TimeSpan? idleTimeout)
        => idleTimeout is { } configured
            ? $"csf daemon: idle-timeout={(long)configured.TotalSeconds}s; stops after that long without a run"
            : "csf daemon: idle-timeout=none; runs until stopped";

    // The daemon's last line says why it left, so that a log ending without it means the process
    // died rather than stopped.
    internal static string DescribeStop(
        DaemonStopReason? stopReason,
        TimeSpan? idleTimeout)
        => stopReason switch
        {
            DaemonStopReason.Cancelled => "csf daemon: stopped; cancelled",
            DaemonStopReason.IdleTimeout =>
                $"csf daemon: stopped; idle for {(long)(idleTimeout?.TotalSeconds ?? 0)}s without a run",
            DaemonStopReason.ShutdownRequested =>
                "csf daemon: stopped; shutdown requested",
            _ => "csf daemon: stopped",
        };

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
                    $"csf {Version}");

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
                args,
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
    /// Binds the shared <see cref="GlobalSocketPath"/> and serves runs for any workspace:
    /// each run takes its workspace from the <see cref="WorkspaceSessionPool"/> through a
    /// <see cref="PooledWorkspaceLoader"/>, keyed by the solution its files belong to.
    /// Repeatable <c>--workspace</c> flags reserve the sessions runs over those folders use;
    /// each loads on its first use.
    /// </summary>
    private static async Task<int> RunDaemonServerAsync(
        CommandLineOptions commandLineOptions)
    {
        PosixSession.Detach();

        // OS-appropriate endpoint identity (Unix socket path / Windows pipe name) and
        // the matching transport, both selected by OperatingSystem.IsWindows().
        var globalSocketPath
            = GlobalEndpoint.Current;

        // What the daemon says outside a run: its stderr, or the file `--log` names (the
        // auto-started daemon's, beside its socket). Opened before the first line, and before
        // RunConsole takes the console, so that a run's writes still go to its client.
        using var daemonLog
            = DaemonLog
                .Begin(
                    commandLineOptions.DaemonLogPath);

        await Console
            .Error
            .WriteLineAsync(
                $"csf daemon: socket={globalSocketPath}");

        await Console
            .Error
            .WriteLineAsync(
                $"csf daemon: pid={Environment.ProcessId}");

        // The lifetime is in the log so that nobody has to guess it: the auto-started daemon
        // is given no idle timeout and runs until it is stopped.
        await Console
            .Error
            .WriteLineAsync(
                DescribeIdleTimeout(
                    commandLineOptions.IdleTimeout));

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: commandLineOptions.MaxSessions,
                onEvict: WriteEvictionToStderr,
                sessionIdle: ResolvePoolSessionIdle(
                    commandLineOptions.SessionIdle));

        PooledWorkspaceLoader pooledWorkspaceLoader
            = new(
                workspaceSessionPool);

        foreach (var root in commandLineOptions
                .WorkspaceRoots)
        {
            var absoluteRoot
                = Path
                    .GetFullPath(
                        root);

            await Console
                .Error
                .WriteLineAsync(
                    pooledWorkspaceLoader
                        .Reserve(
                            absoluteRoot) is { } key
                        ? $"csf daemon: prewarm={key}"
                        : $"csf daemon: no project under {absoluteRoot}; nothing to prewarm");
        }

        // Each run writes to its own client's streams, and stands in its client's working
        // directory. Between runs the daemon stands in the root folder: a folder it was
        // started from could go away, and on Windows it could not, while the daemon stood in it.
        RunConsole.Install();

        Directory
            .SetCurrentDirectory(
                Path.GetPathRoot(Path.GetTempPath()) ?? "/");

        using DaemonServer daemonServer
            = new(
                globalSocketPath: globalSocketPath,
                identity: FormatBuildIdentity
                    .Current
                    .ToString(),
                idleTimeout: commandLineOptions.IdleTimeout,
                runHandler: (
                    error,
                    output,
                    daemonRequest,
                    started,
                    cancellationToken) =>
                    RunForClientAsync(
                        error,
                        output,
                        daemonRequest,
                        started,
                        pooledWorkspaceLoader,
                        cancellationToken),
                sessionAddEager: pooledWorkspaceLoader.AddEagerly,
                sessionInfo: () => workspaceSessionPool.Snapshot(),
                sessionInvalidate: workspaceSessionPool.InvalidateAll,
                sessionInvalidateOne: keyOrRoot =>
                    workspaceSessionPool
                        .Invalidate(
                            pooledWorkspaceLoader
                                .ResolveKey(
                                    keyOrRoot)),
                sessionList: () =>
                    workspaceSessionPool
                        .SnapshotSessions()
                        .Select(
                            WorkspaceSessionSnapshotToInfo)
                        .ToList(),
                sessionRemove: keyOrRoot =>
                    workspaceSessionPool
                        .Remove(
                            pooledWorkspaceLoader
                                .ResolveKey(
                                    keyOrRoot)),
                transportFactory: DaemonTransport.Default);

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

        try
        {
            await daemonServer
                .RunAsync(
                    cancellationTokenSource.Token);

            await Console
                .Error
                .WriteLineAsync(
                    DescribeStop(
                        daemonServer.StopReason,
                        commandLineOptions.IdleTimeout));
        }
        catch (DaemonEndpointInUseException daemonEndpointInUseException)
        {
            // A second daemon started for the same endpoint, by two clients of a concurrent
            // first use: the one that answers on it serves them all, and this one leaves.
            await Console
                .Error
                .WriteLineAsync(
                    $"csf daemon: {daemonEndpointInUseException.Message}; this one exits");
        }

        return 0;
    }

    // The pool's onEvict callback (#207 M2 slice 7): one line per LRU eviction, on the
    // daemon's stderr or in its log file, gives operators a visible trail of which
    // workspaces were dropped, when they were first loaded, and why.
    private static void WriteEvictionToStderr(
        EvictionEvent evictionEvent)
        => Console
            .Error
            .WriteLine(
                $"csf daemon: evicted "
                    + $"workspace={evictionEvent.WorkspaceRoot} "
                    + $"loadedAt={evictionEvent.LoadedAt} "
                    + $"reason={evictionEvent.Reason}");

    // Serves a client's run in the daemon: the same RunInProcessAsync the client would run
    // itself, with its arguments, files, working directory and environment, and writing to
    // its streams, but with its workspace from the pool. The run goes to its end once begun,
    // as it would in the client's process.
    private static async Task<int> RunForClientAsync(
        TextWriter error,
        TextWriter output,
        DaemonRequest daemonRequest,
        Action started,
        IWorkspaceLoader workspaceLoader,
        CancellationToken cancellationToken)
    {
        // A client folder the daemon cannot stand in fails the run before it begins: the
        // client is told nothing was written, and formats in its own process instead.
        using var clientProcessState
            = ClientProcessState
                .Apply(
                    daemonRequest
                        .EnvironmentVariables
                        ?? new Dictionary<string, string>(),
                    daemonRequest
                        .WorkingDirectory
                        ?? Directory.GetCurrentDirectory());

        started();

        using var runConsole
            = RunConsole
                .Use(
                    error,
                    output);

        return await RunInProcessAsync(
            CommandLineOptions
                .Parse(
                    [
                        ..daemonRequest.Arguments ?? []
                    ]),
            [
                ..daemonRequest.Files ?? []
            ],
            workspaceLoader);
    }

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
    /// Runs csf through the daemon, the default for <c>csf &lt;path&gt;</c> (the in-process run
    /// is the <c>--no-daemon</c> opt-out). Starts the daemon when none is running, then hands
    /// it the whole run: the arguments, the files found, the working directory and the
    /// environment. The daemon runs the same <see cref="RunInProcessAsync"/>, and the run's
    /// output and exit code come back as this process would have made them.
    /// <para>
    /// The run stays in this process when it asks for diagnostics (see
    /// <see cref="DiagnosticsVariables"/>), when the daemon is serving another run, and when the
    /// daemon cannot be reached or does not take the run on, which it says on stderr. A daemon
    /// that stops part way through a run is reported, and the run is not repeated: part of it
    /// may be written.
    /// </para>
    /// </summary>
    private static async Task<int> RunDaemonClientAsync(
        string[] args,
        CommandLineOptions commandLineOptions,
        List<string> files)
    {
        var environment
            = ClientProcessState.Current();

        if (DiagnosticsVariables.AnySet(environment))
        {
            return await RunInProcessAsync(
                commandLineOptions,
                files);
        }

        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn
                    .TryConnectOrSpawnAsync(
                        DaemonSpawnTarget.Self());
        }
        catch (InvalidOperationException invalidOperationException)
        {
            return await RunInProcessInsteadAsync(
                commandLineOptions,
                files,
                invalidOperationException.Message);
        }

        var daemonRunResult
            = await daemonClient
                .RunAsync(
                    new DaemonRequest(
                        Op: DaemonOp.Run,
                        Workspace: null)
                    {
                        Arguments = args,
                        EnvironmentVariables = environment,
                        Files = files,
                        WorkingDirectory = Directory.GetCurrentDirectory(),
                    },
                    Console.Error,
                    Console.Out);

        switch (daemonRunResult.Outcome)
        {
            case DaemonRunOutcome.Busy:
            {
                // The slowest path, taken exactly when the machine is already busy: say why
                // this run takes the cold start, so that it is not read as csf being slow.
                await Console
                    .Error
                    .WriteLineAsync(
                        BusyFallbackMessage);

                return await RunInProcessAsync(
                    commandLineOptions,
                    files);
            }
            case DaemonRunOutcome.Completed:
            {
                return daemonRunResult
                    .ExitCode;
            }
            case DaemonRunOutcome.Interrupted:
            {
                await Console
                    .Error
                    .WriteLineAsync(
                        $"csf: the run in the daemon did not finish ({daemonRunResult
                            .Error}); some files may be written");

                return 2;
            }
            default:
            {
                return await RunInProcessInsteadAsync(
                    commandLineOptions,
                    files,
                    daemonRunResult.Error);
            }
        }
    }

    private static async Task<int> RunInProcessInsteadAsync(
        CommandLineOptions commandLineOptions,
        List<string> files,
        string? reason)
    {
        await Console
            .Error
            .WriteLineAsync(
                $"csf: daemon unavailable ({reason}); formatting in-process");

        return await RunInProcessAsync(
            commandLineOptions,
            files);
    }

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
    // fallback). Owns the .editorconfig resolution and the
    // parallel format loop. Extracted from Main so the two callers share it (DRY).
    // Internal so the fallback target can be exercised directly in tests without
    // standing up a daemon socket.
    // -------------------------------------------------------------------------
    /// <summary>
    /// The whole of a csf run over <paramref name="files"/>: the config, the whole-set
    /// pre-pass over the workspace <paramref name="workspaceLoader"/> gives (a load of its own
    /// when none is given), then every file. The daemon runs it for its clients with the
    /// pool's loader; the output is the same wherever the workspace came from.
    /// </summary>
    internal static async Task<int> RunInProcessAsync(
        CommandLineOptions commandLineOptions,
        List<string> files,
        IWorkspaceLoader? workspaceLoader = null)
    {
        // What the run reads from disk is kept for the run alone: a daemon serves the next run
        // from the same process, and it must see the projects as they are then.
        using var runScope
            = Csf
                .Workspace
                .Loading
                .RunScope
                .Begin();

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

        // Reorder is a RUN-level decision: a dimension is on only when EVERY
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

        FormatRunner formatRunner
            = new(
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
                        workspaceLoader)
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
                    prePassResult.DeadCandidateFiles,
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

        // Null in a run of its own, which formats every file.
        var cleanFileGate
            = CleanFileGate
                .For(
                    memberReorderEnabled,
                    prePassResult,
                    csfConfigResolver);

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
                            = cleanFileGate is null
                                ? await formatRunner
                                    .FormatAsync(
                                        cancellationToken: ct,
                                        checkOnly: commandLineOptions.CheckOnly,
                                        path: file,
                                        presuppliedSource: reorderedSource,
                                        useWorkspace: commandLineOptions.UseWorkspace)
                                : await cleanFileGate
                                    .FormatAsync(
                                        cancellationToken: ct,
                                        checkOnly: commandLineOptions.CheckOnly,
                                        formatRunner: formatRunner,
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

                        // Advisory naming warnings (spec § 12) surface for every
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
        }

        cleanFileGate
            ?.SayWhatItDid(
                files.Count);

        // A no-op unless CSF_FINE_TIMINGS=1; on its own, not only beside CSF_PHASE_TIMINGS
        // (audit CLI, 2026-12-13: the fine profile printed nothing without the phase one).
        Csf
            .Domain
            .PerfTimers
            .Report(
                Console.Error);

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

    // 1d: non-fatal naming advisories (spec § 12) go to stderr, like errors,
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

    // The routing decision: the daemon is the default execution path;
    // formatting runs in-process only when the user opts out via --no-daemon (or
    // the CSF_NO_DAEMON env, which CommandLineOptions.Parse folds into NoDaemon).
    // Extracted per rule 2 so the branch reads as a sentence and the decision has
    // a single tested seam.
    internal static bool ShouldUseDaemon(
        CommandLineOptions commandLineOptions)
        => !commandLineOptions
            .NoDaemon;
}
