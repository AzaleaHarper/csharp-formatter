using System.Reflection;
using System.Text;
using Csf.Daemon;
using Csf.Daemon.Transport;
using Csf.Domain;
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

    // The informational version names the build: the number in Csf.Cli.csproj, which a
    // release stamps with its tag, and +<commit> after it when the build ran in a clone
    // (CsfSourceRevision).
    internal static string Version
        => typeof(Program)
            .Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
        ?? "unknown";

    // What `--check --diff` prints for a caller outside the files given: the lines between the
    // file as it is and the text the reorder would write. The caller was not formatted, so
    // its text is read here; a file that cannot be read any more gets a warning and no diff.
    // `shownPath` is the path as the run's lines name it.
    internal static async Task<string> CallerDiffAsync(
        DiffBudget diffBudget,
        string path,
        string shownPath,
        string text)
    {
        string onDisk;

        try
        {
            onDisk
                = (await Csf.Io.SourceFileReader.ReadAsync(
                    path,
                    CancellationToken.None))
                    .Text;
        }
        catch (Exception exception)
        {
            await Console.Error
                .WriteLineAsync(
                    $"warning: {shownPath}: no diff, the file could not be read: {exception.Message}");

            return "";
        }

        return diffBudget.BlockFor(
            UnifiedDiff.LabelFor(
                path,
                Directory.GetCurrentDirectory()),
            text,
            onDisk);
    }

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
            DaemonStopReason.IdleTimeout => $"csf daemon: stopped; idle for {(long)(idleTimeout?.TotalSeconds ?? 0)}s without a run",
            DaemonStopReason.ShutdownRequested => "csf daemon: stopped; shutdown requested",
            _ => "csf daemon: stopped",
        };

    public static async Task<int> Main(
        string[] args)
    {
        CommandLineOptions commandLineOptions;

        try
        {
            commandLineOptions
                = CommandLineOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error
                .WriteLineAsync(ex.Message);

            return 3;
        }

        if (commandLineOptions.ShowHelp)
        {
            Console.WriteLine(CommandLineOptions.HelpText);

            return 0;
        }

        if (commandLineOptions.ShowVersion)
        {
            Console.WriteLine($"csf {Version}");

            return 0;
        }

        // --status and --stop are clients of a running daemon, so they go before
        // RunDaemonServerAsync, which would bind the endpoint itself.
        if (commandLineOptions.DaemonServer && commandLineOptions.DaemonStatus)
        {
            return await DaemonStatusCommand.RunAsync(
                cancellationToken: CancellationToken.None,
                emitJson: commandLineOptions.EmitJson);
        }

        if (commandLineOptions.DaemonServer && commandLineOptions.DaemonStop)
        {
            return await DaemonStopCommand.RunAsync(CancellationToken.None);
        }

        if (commandLineOptions.DaemonAddWorkspace is { } addRoot)
        {
            return await DaemonAdminCommand.AddWorkspaceAsync(
                commandLineOptions.EmitJson,
                addRoot,
                CancellationToken.None);
        }

        if (commandLineOptions.DaemonRemoveWorkspace is { } removeRoot)
        {
            return await DaemonAdminCommand.RemoveWorkspaceAsync(
                commandLineOptions.EmitJson,
                removeRoot,
                CancellationToken.None);
        }

        if (commandLineOptions.ShowTui)
        {
            return await DaemonTuiCommand.RunAsync(CancellationToken.None);
        }

        if (commandLineOptions.DaemonServer)
        {
            return await RunDaemonServerAsync(commandLineOptions);
        }

        if (commandLineOptions.Stdin)
        {
            return await RunStandardInputAsync(
                args,
                commandLineOptions);
        }

        List<string> files;

        try
        {
            files
                = DiscoverFiles(commandLineOptions);
        }
        catch (Exception ex)
        {
            await Console.Error
                .WriteLineAsync(ex.Message);

            return 3;
        }

        if (files.Count == 0)
        {
            // Most commits change no C# file: a run over git's changes that finds none has
            // nothing to say, so that a hook stays silent on success.
            if (!commandLineOptions.ChangedFilesMode)
            {
                await Console.Error
                    .WriteLineAsync("no files found");
            }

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

        var globalSocketPath
            = GlobalEndpoint.Current;

        // What the daemon says outside a run: its stderr, or the file `--log` names (the
        // auto-started daemon's, beside its socket). Opened before the first line, and before
        // RunConsole takes the console, so that a run's writes still go to its client.
        using var daemonLog
            = DaemonLog.Begin(commandLineOptions.DaemonLogPath);

        await Console.Error
            .WriteLineAsync($"csf daemon: socket={globalSocketPath}");

        await Console.Error
            .WriteLineAsync($"csf daemon: pid={Environment.ProcessId}");

        // The lifetime is in the log so that nobody has to guess it: the auto-started daemon
        // is given no idle timeout and runs until it is stopped.
        await Console.Error
            .WriteLineAsync(
                DescribeIdleTimeout(commandLineOptions.IdleTimeout));

        using WorkspaceSessionPool workspaceSessionPool
            = new(
                maxSessions: commandLineOptions.MaxSessions,
                onEvict: WriteEvictionToStderr,
                sessionIdle: ResolvePoolSessionIdle(
                    commandLineOptions.SessionIdle));

        PooledWorkspaceLoader pooledWorkspaceLoader
            = new(workspaceSessionPool);

        foreach (var root in commandLineOptions.WorkspaceRoots)
        {
            var absoluteRoot
                = Path.GetFullPath(root);

            await Console.Error
                .WriteLineAsync(
                    pooledWorkspaceLoader.Reserve(absoluteRoot) is { } key
                        ? $"csf daemon: prewarm={key}"
                        : $"csf daemon: no project under {absoluteRoot}; nothing to prewarm");
        }

        // Each run writes to its own client's streams, and stands in its client's working
        // directory. Between runs the daemon stands in the root folder: a folder it was
        // started from could go away, and on Windows it could not, while the daemon stood in it.
        RunConsole.Install();

        Directory.SetCurrentDirectory(
            Path.GetPathRoot(Path.GetTempPath())
                ?? "/");

        using DaemonServer daemonServer
            = new(
                globalSocketPath: globalSocketPath,
                identity: FormatBuildIdentity.Current
                    .ToString(),
                idleTimeout: commandLineOptions.IdleTimeout,
                runHandler: (error,
                             output,
                             daemonRequest,
                             started,
                             cancellationToken) => RunForClientAsync(
                                 error,
                                 output,
                                 daemonRequest,
                                 started,
                                 pooledWorkspaceLoader,
                                 cancellationToken),
                sessionAddEager: pooledWorkspaceLoader.AddEagerly,
                sessionInfo: () => workspaceSessionPool.Snapshot(),
                sessionInvalidate: workspaceSessionPool.InvalidateAll,
                sessionInvalidateOne: keyOrRoot => workspaceSessionPool
                    .Invalidate(
                        pooledWorkspaceLoader.ResolveKey(keyOrRoot)),
                sessionList: () => workspaceSessionPool
                    .SnapshotSessions()
                    .Select(WorkspaceSessionSnapshotToInfo)
                    .ToList(),
                sessionRemove: keyOrRoot => workspaceSessionPool.Remove(
                    pooledWorkspaceLoader.ResolveKey(keyOrRoot)),
                transportFactory: DaemonTransport.Default);

        using CancellationTokenSource cancellationTokenSource = new();

        Console.CancelKeyPress
            += (_,
                e) =>
            {
                e.Cancel
                    = true;

                cancellationTokenSource.Cancel();
            };

        try
        {
            await daemonServer.RunAsync(cancellationTokenSource.Token);

            await Console.Error
                .WriteLineAsync(
                    DescribeStop(
                        daemonServer.StopReason,
                        commandLineOptions.IdleTimeout));
        }
        catch (DaemonEndpointInUseException daemonEndpointInUseException)
        {
            // A second daemon started for the same endpoint, by two clients of a concurrent
            // first use: the one that answers on it serves them all, and this one leaves.
            await Console.Error
                .WriteLineAsync(
                    $"csf daemon: {daemonEndpointInUseException.Message}; this one exits");
        }

        return 0;
    }

    // One line per eviction in the daemon's log: which workspace was dropped, when it was
    // loaded, and why.
    private static void WriteEvictionToStderr(
        EvictionEvent evictionEvent)
        => Console.Error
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
            = ClientProcessState.Apply(
                daemonRequest.EnvironmentVariables
                    ?? new Dictionary<string, string>(),
                daemonRequest.WorkingDirectory
                    ?? Directory.GetCurrentDirectory());

        started();

        using var runConsole
            = RunConsole.Use(
                error,
                output);

        return await RunInProcessAsync(
            CommandLineOptions.Parse(
                [
                    ..daemonRequest.Arguments ?? [],
                ]),
            [
                ..daemonRequest.Files ?? [],
            ],
            daemonRequest.Source,
            workspaceLoader);
    }

    // The pool's snapshot as the protocol says it, so the pool's own record stays off the
    // wire.
    private static WorkspaceSessionInfo WorkspaceSessionSnapshotToInfo(
        WorkspaceSessionSnapshot workspaceSessionSnapshot)
        => new(
            LastAcquiredAt: workspaceSessionSnapshot
                .LastAcquiredAt
                .ToString("o"),
            LeaseCount: workspaceSessionSnapshot.LeaseCount,
            LoadedAt: workspaceSessionSnapshot.LoadedAt,
            MarkedForEviction: workspaceSessionSnapshot.MarkedForEviction,
            TrackedFileCount: workspaceSessionSnapshot.TrackedFileCount,
            WorkspaceRoot: workspaceSessionSnapshot.WorkspaceRoot);

    /// <summary>
    /// <c>csf --stdin &lt;path&gt;</c>: formats standard input as the content of the path and
    /// writes the result to standard output, and nothing else there; what the run says goes to
    /// stderr. Through the daemon like a run over files, the text travelling in the request;
    /// the daemon has no stdin of the client's to read.
    /// </summary>
    private static async Task<int> RunStandardInputAsync(
        string[] args,
        CommandLineOptions commandLineOptions)
    {
        string source;

        try
        {
            source
                = await StandardInputSource.ReadAsync();
        }
        catch (DecoderFallbackException)
        {
            await Console.Error
                .WriteLineAsync("error: standard input is not valid UTF-8");

            return 2;
        }

        StandardOutputEncoding.UseUtf8WhenRedirected();

        List<string> files
            =
            [
                Path.GetFullPath(commandLineOptions.Paths[0]),
            ];

        if (ShouldUseDaemon(commandLineOptions))
        {
            return await RunDaemonClientAsync(
                args,
                commandLineOptions,
                files,
                source);
        }

        return await RunInProcessAsync(
            commandLineOptions,
            files,
            source);
    }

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
        List<string> files,
        string? source = null)
    {
        var environment
            = ClientProcessState.Current();

        if (DiagnosticsVariables.AnySet(environment))
        {
            return await RunInProcessAsync(
                commandLineOptions,
                files,
                source);
        }

        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn.TryConnectOrSpawnAsync(
                    DaemonSpawnTarget.Self());
        }
        catch (InvalidOperationException invalidOperationException)
        {
            return await RunInProcessInsteadAsync(
                commandLineOptions,
                files,
                invalidOperationException.Message,
                source);
        }

        var daemonRunResult
            = await daemonClient.RunAsync(
                new DaemonRequest(
                    Op: DaemonOp.Run,
                    Workspace: null)
                {
                    Arguments = args,
                    EnvironmentVariables = environment,
                    Files = files,
                    Source = source,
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
                await Console.Error
                    .WriteLineAsync(BusyFallbackMessage);

                return await RunInProcessAsync(
                    commandLineOptions,
                    files,
                    source);
            }
            case DaemonRunOutcome.Completed:
            {
                return daemonRunResult.ExitCode;
            }
            case DaemonRunOutcome.Interrupted:
            {
                await Console.Error
                    .WriteLineAsync(
                        $"csf: the run in the daemon did not finish ({daemonRunResult.Error}); some files may be written");

                return 2;
            }
            default:
            {
                return await RunInProcessInsteadAsync(
                    commandLineOptions,
                    files,
                    daemonRunResult.Error,
                    source);
            }
        }
    }

    private static async Task<int> RunInProcessInsteadAsync(
        CommandLineOptions commandLineOptions,
        List<string> files,
        string? reason,
        string? source)
    {
        await Console.Error
            .WriteLineAsync(
                $"csf: daemon unavailable ({reason}); formatting in-process");

        return await RunInProcessAsync(
            commandLineOptions,
            files,
            source);
    }

    private static List<string> DiscoverFiles(
        CommandLineOptions commandLineOptions)
    {
        if (commandLineOptions.ChangedFilesMode)
        {
            return ChangedFiles.Discover(
                commandLineOptions
                    .Paths
                    .Count
                    > 0
                    ? commandLineOptions.Paths[0]
                    : null,
                commandLineOptions.Since)
                .ToList();
        }

        return FileDiscovery.Discover(
            commandLineOptions.Paths,
            warning => Console.Error
                .WriteLine(warning))
            .ToList();
    }

    // `--session-idle 0` parses as zero and means no eviction, which the pool spells null.
    internal static TimeSpan? ResolvePoolSessionIdle(
        TimeSpan sessionIdle)
        => sessionIdle == TimeSpan.Zero
        ? null
        : sessionIdle;

    /// <summary>
    /// The whole of a csf run over <paramref name="files"/>: the config, the whole-set
    /// pre-pass over the workspace <paramref name="workspaceLoader"/> gives (a load of its own
    /// when none is given), then every file. The daemon runs it for its clients with the
    /// pool's loader; the output is the same wherever the workspace came from.
    /// <paramref name="source"/> is the text of the one file in <paramref name="files"/> for a
    /// run over standard input: formatted in the file's place, written to standard output.
    /// </summary>
    internal static async Task<int> RunInProcessAsync(
        CommandLineOptions commandLineOptions,
        List<string> files,
        string? source = null,
        IWorkspaceLoader? workspaceLoader = null)
    {
        // What the run reads from disk is kept for the run alone: a daemon serves the next run
        // from the same process, and it must see the projects as they are then.
        using var runScope = Csf.Workspace.Loading.RunScope.Begin();

        var csfConfigResolver
            = Csf.Workspace.CsfConfigResolver.ForScope(
                files
                    .Select(Path.GetFullPath)
                    .ToList());

        // A repository that names its csf (csf_required_version) is formatted by that version
        // only: another one stops here, before it reads a file.
        if (RequiredVersion.RefusalFor(
            files.Select(
                file => csfConfigResolver
                    .For(
                        Path.GetFullPath(file))
                    .RawKeys),
            Version) is { } refusal)
        {
            await Console.Error
                .WriteLineAsync(refusal);

            return RequiredVersion.ExitCode;
        }

        // A reorder is on for the run only when every in-scope file leaves it on. For is
        // memoized, so resolving each file here also warms the per-file loop's cache.
        var memberReorderEnabled
            = files.All(
                file => csfConfigResolver
                    .For(
                        Path.GetFullPath(file))
                    .ReorderMembers);

        // Of the parameter reorder, the value that holds back most decides for the run: one
        // file that says `false` switches it off, else one that says `internal` keeps every
        // signature code outside the repository can call (a signature and its callers are
        // in different files, so no file can decide for itself).
        var parameterReorder
            = files
                .Select(
                    file => csfConfigResolver
                        .For(
                            Path.GetFullPath(file))
                        .ReorderParameters)
                .DefaultIfEmpty(ParameterReorderMode.All)
                .Min();

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: memberReorderEnabled,
                resolver: csfConfigResolver);

        var changedCount
            = 0;

        // The lines `--check --diff` may print over the whole run; null when no diff is asked.
        var diffBudget
            = commandLineOptions.Diff
            ? new DiffBudget()
            : null;

        var erroredCount
            = 0;

        var phaseTimings
            = string.Equals(
                Environment.GetEnvironmentVariable("CSF_PHASE_TIMINGS"),
                "1",
                StringComparison.Ordinal);

        var prePassStopwatch
            = phaseTimings
            ? System.Diagnostics.Stopwatch.StartNew()
            : null;

        // Every line the run prints names a file the way the path that chose it was typed.
        var shownPaths
            = ShownPaths.For(
                commandLineOptions.Paths,
                Directory.GetCurrentDirectory());

        var prePassResult
            = await PrePassAsync(
                commandLineOptions.UseWorkspace,
                files,
                memberReorderEnabled,
                parameterReorder,
                source,
                workspaceLoader);

        ReportInactiveCodeWarnings(
            prePassResult.InactiveCodeWarnings,
            shownPaths);

        // Published here, after the await, not by the pre-pass: a write to the AsyncLocal
        // inside an awaited callee does not reach the awaiter, and the format loop's tasks
        // inherit this method's context.
        if (prePassResult.WorkspaceModel is not null)
        {
            SemanticModelProvider.SetActiveWorkspace(
                prePassResult.WorkspaceModel,
                prePassResult.DeadCandidateFiles,
                prePassResult.WorkspaceModel?.IsFullySound
                    ?? false);
        }

        if (prePassStopwatch is not null)
        {
            await Console.Error
                .WriteLineAsync(
                    $"[phase] pre-pass: {prePassStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s");
        }

        if (prePassResult.ReorderDisabledReason is not null)
        {
            await Console.Error
                .WriteLineAsync($"csf: {prePassResult.ReorderDisabledReason}");
        }

        if (prePassResult.KeptForOutsideCallers > 0)
        {
            await Console.Error
                .WriteLineAsync(
                    $"csf: csf_reorder_parameters = internal kept the parameter order of {prePassResult.KeptForOutsideCallers} signature(s) that code outside this repository can call");
        }

        var reorderedSources
            = prePassResult.InScope;

        // Null in a run of its own, which formats every file.
        var cleanFileGate
            = CleanFileGate.For(
                memberReorderEnabled,
                prePassResult,
                csfConfigResolver);

        var perFileStopwatch
            = phaseTimings
            ? System.Diagnostics.Stopwatch.StartNew()
            : null;

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
            },
            async (file,
                   ct) =>
            {
                reorderedSources.TryGetValue(
                    file,
                    out string? reorderedSource);

                prePassResult
                    .InScopeParameterReorder
                    .TryGetValue(
                        file,
                        out string? parameterReorderSource);

                var formatResult
                    // A run over standard input formats bytes that are not the file's,
                    // so the clean-file memo must neither answer for it nor learn from
                    // it: it goes past the gate.
                    = cleanFileGate is null || source is not null
                    ? await formatRunner.FormatAsync(
                        cancellationToken: ct,
                        // A diff is made from the two texts, so the run asks for them.
                        captureText: source is not null
                            || diffBudget is not null,
                        checkOnly: commandLineOptions.CheckOnly,
                        parameterReorderSource: parameterReorderSource,
                        path: file,
                        presuppliedSource: reorderedSource,
                        sourceText: source,
                        useWorkspace: commandLineOptions.UseWorkspace)
                    : await cleanFileGate.FormatAsync(
                        cancellationToken: ct,
                        captureText: diffBudget is not null,
                        checkOnly: commandLineOptions.CheckOnly,
                        formatRunner: formatRunner,
                        parameterReorderSource: parameterReorderSource,
                        path: file,
                        presuppliedSource: reorderedSource,
                        useWorkspace: commandLineOptions.UseWorkspace);

                switch (formatResult.Status)
                {
                    case FormatStatus.Changed:
                    {
                        Interlocked.Increment(ref changedCount);

                        await ReportChangedAsync(
                            commandLineOptions.CheckOnly,
                            diffBudget,
                            formatResult,
                            shownPaths,
                            source);

                        break;
                    }
                    case FormatStatus.Errored:
                    {
                        Interlocked.Increment(ref erroredCount);

                        await ReportErroredAsync(
                            formatResult,
                            shownPaths);

                        break;
                    }
                    case FormatStatus.NoChange:
                    {
                        await ReportUnchangedAsync(
                            commandLineOptions.CheckOnly,
                            formatResult,
                            source);

                        break;
                    }
                }

                // Warnings are said for every file that did not error, reformatted or not.
                await ReportWarningsAsync(
                    formatResult,
                    shownPaths);
            });

        if (perFileStopwatch is not null)
        {
            await Console.Error
                .WriteLineAsync(
                    $"[phase] per-file format: {perFileStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s over {files.Count} files");
        }

        cleanFileGate?.SayWhatItDid(files.Count);

        // A no-op unless CSF_FINE_TIMINGS=1, on its own, not only beside CSF_PHASE_TIMINGS.
        Csf.Domain.PerfTimers.Report(Console.Error);

        // The callers outside the formatting scope belong to the reorders already written
        // in scope, so they are written even when some file errored: a file the reorder
        // could not rewrite blocked every reorder it takes part in, so an error elsewhere
        // says nothing about these.
        var outOfScopeCount
            = await ApplyOutOfScopeRewritesAsync(
                commandLineOptions.CheckOnly,
                diffBudget,
                prePassResult.OutOfScope,
                shownPaths);

        if (diffBudget?.ClosingNotice() is { } closingNotice)
        {
            Console.WriteLine(closingNotice);
        }

        // The run's last line counts what it did. A run over standard input is a filter:
        // its standard output is the text, and it has one file.
        if (source is null
            && RunSummary.Line(
                changedCount + outOfScopeCount,
                commandLineOptions.CheckOnly,
                erroredCount) is { } summary)
        {
            Console.WriteLine(summary);
        }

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

    private static async Task<ParameterReorderPrePass.PrePassResult> PrePassAsync(
        bool useWorkspace,
        List<string> files,
        bool memberReorderEnabled,
        ParameterReorderMode parameterReorder,
        string? source,
        IWorkspaceLoader? workspaceLoader)
    {
        if (!useWorkspace)
        {
            return EmptyPrePassResult;
        }

        if (source is not null)
        {
            return ParameterReorderPrePass.RunForText(
                memberReorderEnabled,
                files[0],
                source,
                workspaceLoader);
        }

        return await ParameterReorderPrePass.RunAsync(
            files,
            memberReorderEnabled,
            parameterReorder,
            workspaceLoader);
    }

    // The calls in inactive #if code the parameter reorder could not rewrite, which the
    // pre-pass found: said once a run, before any file's line.
    private static void ReportInactiveCodeWarnings(
        IReadOnlyList<InactiveCodeWarning>? inactiveCodeWarnings,
        ShownPaths shownPaths)
    {
        foreach (var warning in inactiveCodeWarnings ?? [])
        {
            Console.Error
                .WriteLine(
                    $"warning: {shownPaths.Of(warning.Path)}:{warning.Line}: {warning.Message}");
        }
    }

    private static async Task ReportChangedAsync(
        bool checkOnly,
        DiffBudget? diffBudget,
        FormatResult result,
        ShownPaths shownPaths,
        string? source)
    {
        if (source is not null)
        {
            if (!checkOnly)
            {
                await Console.Out
                    .WriteAsync(result.FormattedText);
            }
            else if (diffBudget is not null)
            {
                // A check of standard input prints nothing else, so the diff stands alone.
                Console.Out
                    .Write(
                        DiffOf(
                            diffBudget,
                            result));
            }

            return;
        }

        if (diffBudget is null)
        {
            Console.WriteLine(
                $"{FormatActionVerb(checkOnly)}: {shownPaths.Of(result.Path)}");

            return;
        }

        // The file's line and its diff in one write: files are checked side by side, and the
        // lines of two of them must not mix.
        Console.Out
            .Write(
                $"{FormatActionVerb(checkOnly)}: {shownPaths.Of(result.Path)}{Environment.NewLine}{DiffOf(
                    diffBudget,
                    result)}");
    }

    // What `--check --diff` prints for a file that would change: the lines that differ
    // between the text read and the text csf would write, or nothing when the run has printed
    // its share of diff lines.
    private static string DiffOf(
        DiffBudget diffBudget,
        FormatResult result)
        => diffBudget.BlockFor(
            UnifiedDiff.LabelFor(
                result.Path,
                Directory.GetCurrentDirectory()),
            result.FormattedText ?? "",
            result.OriginalText ?? "");

    private static string FormatActionVerb(
        bool checkOnly)
        => checkOnly
        ? "would format"
        : "formatted";

    // `error: <path>:<line>:<column>: <what>`, with the line and the column when the error has
    // a place in the file; the path stands once.
    private static Task ReportErroredAsync(
        FormatResult result,
        ShownPaths shownPaths)
    {
        var place
            = (result.ErrorLine,
               result.ErrorColumn) switch
            {
                ({ } line,
                 { } column) => $":{line}:{column}",
                ({ } line,
                 null) => $":{line}",
                _ => "",
            };

        return Console.Error
            .WriteLineAsync(
                $"error: {shownPaths.Of(result.Path)}{place}: {result.ErrorMessage}");
    }

    // An editor takes stdout as the buffer whatever csf found, so an unchanged input goes
    // back too; a file left alone (a skip marker, generated code) has no formatted text, and
    // the input stands for it.
    private static async Task ReportUnchangedAsync(
        bool checkOnly,
        FormatResult result,
        string? source)
    {
        if (source is null || checkOnly)
        {
            return;
        }

        await Console.Out
            .WriteAsync(
                result.FormattedText ?? source);
    }

    // Warnings go to stderr, like errors, so stdout stays the formatter's output alone.
    private static async Task ReportWarningsAsync(
        FormatResult result,
        ShownPaths shownPaths)
    {
        foreach (string warning in result.Warnings)
        {
            await Console.Error
                .WriteLineAsync(
                    $"warning: {shownPaths.Of(result.Path)}: {warning}");
        }
    }

    // Writes (or, under --check, reports) the out-of-scope caller files the reorder
    // had to rewrite. Returns the count, which feeds the --check exit code.
    private static async Task<int> ApplyOutOfScopeRewritesAsync(
        bool checkOnly,
        DiffBudget? diffBudget,
        IReadOnlyDictionary<string, string> outOfScope,
        ShownPaths shownPaths)
    {
        foreach (var (path, text) in outOfScope)
        {
            await ApplyOutOfScopeRewriteAsync(
                checkOnly,
                diffBudget,
                path,
                shownPaths.Of(path),
                text);
        }

        return outOfScope.Count;
    }

    private static async Task ApplyOutOfScopeRewriteAsync(
        bool checkOnly,
        DiffBudget? diffBudget,
        string path,
        string shownPath,
        string text)
    {
        if (checkOnly)
        {
            await Console.Error
                .WriteLineAsync($"would rewrite caller: {shownPath}");

            if (diffBudget is not null)
            {
                Console.Out
                    .Write(
                        await CallerDiffAsync(
                            diffBudget,
                            path,
                            shownPath,
                            text));
            }

            return;
        }

        // Verbatim, so the caller keeps its own line endings: the reorder edited only the
        // calls in it, and csf does not format a file outside the scope it was given.
        await Csf.Io.SourceFileWriter.WriteFinalizedAsync(
            text,
            path,
            utf8Bom: false);

        Console.WriteLine($"rewrote caller: {shownPath}");
    }

    private static bool CheckModeFoundChanges(
        int changedCount,
        bool checkOnly)
        => checkOnly
        && changedCount > 0;

    // The daemon is the default; --no-daemon and CSF_NO_DAEMON (folded into NoDaemon by
    // the parser) opt out.
    internal static bool ShouldUseDaemon(
        CommandLineOptions commandLineOptions)
        => !commandLineOptions.NoDaemon;
}
