using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Daemon;

/// <summary>
/// A warm workspace held by the daemon across format requests. Loads the
/// <see cref="WorkspaceModel"/> once (at first use) and keeps it fresh via
/// per-request mtime checks on .editorconfig and project files.
/// <para>
/// Invalidation policy (conservative — correctness over speed):
/// <list type="bullet">
///   <item>Any <c>.editorconfig</c> or <c>.csproj</c> file in the workspace
///   whose mtime has advanced since load triggers a full workspace reload.</item>
///   <item><c>.cs</c> content changes intentionally do NOT invalidate the session.
///   There are no cross-file rules yet (deferred — #181), and single-file formatting
///   re-binds the current tree via <c>SemanticModelProvider.ForSingleTree</c> per
///   request, so a sibling's edited content cannot change another file's output today.
///   Watching <c>.cs</c> would also storm the session: the daemon FORMAT flow has the
///   client write formatted <c>.cs</c> back to disk, which the workspace-tree
///   <see cref="FileSystemWatcher"/> would observe and reload on, per file, mid-batch.
///   Revisit (debounced/incremental, not reload-storm) when #181's first CrossFile rule lands.</item>
///   <item>When the workspace cannot be loaded (no project files, restore failure)
///   the session falls back to file-only mode (null <see cref="WorkspaceModel"/>).</item>
/// </list>
/// </para>
/// <para>
/// Thread safety: Phase 4 RW lock — multiple concurrent <see cref="Snapshot"/>
/// callers serve from a coherent capture under a brief read lock; writers
/// (<see cref="Invalidate"/>, the FSW callback, stale-state reloads) take
/// the write lock briefly to swap state. Snapshots are immutable and survive
/// across invalidations.
/// </para>
/// </summary>
public sealed class WorkspaceSession
    : IDisposable
{
    private bool _isDisposed;

    // Null until first format request (lazy load) or after a reload that found
    // no projects (file-only mode — no LoadResult to hold).
    private SessionState? _state;

    private readonly ReaderWriterLockSlim _stateLock
        = new(
            LockRecursionPolicy.NoRecursion);

    // Eagerly drops _state when a watched file changes — covers cases the mtime-poll
    // path doesn't (new .editorconfig / .csproj files appearing in subdirs). Watches the
    // SAME extension set as the mtime poll (.editorconfig + .csproj, see IsWatchedExtension);
    // it deliberately does NOT watch .cs (no cross-file rules yet — #181 — and watching .cs
    // would storm the session against the client's own formatted-output writes). Null on
    // platforms where the watcher fails to start (the mtime poll inside Snapshot stays
    // as the unconditional fallback). Created lazily on the first load so the FSW
    // doesn't start watching until the session is actually used.
    private FileSystemWatcher? _watcher;

    private readonly string _workspaceRoot;

    /// <summary>
    /// Initializes the session for the given <paramref name="workspaceRoot"/>.
    /// The workspace is loaded lazily on the first call to <see cref="Snapshot"/>.
    /// </summary>
    public WorkspaceSession(
        string workspaceRoot)
        => _workspaceRoot = Path.GetFullPath(workspaceRoot);

    /// <summary>
    /// Peek at the underlying <c>SessionState</c>'s <c>LoadedAt</c> without forcing a load.
    /// Returns null on an unloaded session. Used by <see cref="WorkspaceSessionPool"/> eviction
    /// telemetry (populates <see cref="EvictionEvent.LoadedAt"/> without triggering a full
    /// <c>LoadSession</c> on a session being evicted) and by tests that observe load state
    /// without provoking it. Format-request paths must use <see cref="Snapshot"/>.
    /// </summary>
    public DateTimeOffset? LastLoadedAtOrNull
    {
        get
        {
            if (_isDisposed)
            {
                return null;
            }

            try
            {
                _stateLock
                    .EnterReadLock();

                try
                {
                    return _state
                        ?.LoadedAt;
                }
                finally
                {
                    _stateLock
                        .ExitReadLock();
                }
            }
            catch (ObjectDisposedException)
            {
                // Race with Dispose — the lock was torn down between our outer
                // _disposed check and EnterReadLock. Telemetry callers can
                // tolerate a missing timestamp; return null instead of throwing.
                return null;
            }
        }
    }

    /// <summary>
    /// Peek at the underlying <c>SessionState</c> as an immutable <see cref="WorkspaceSnapshot"/>
    /// without forcing a load. Returns null on an unloaded session, on a disposed session, or
    /// when racing with disposal. Used by <see cref="WorkspaceSessionPool"/> aggregate methods
    /// (<c>op:ping</c>'s <see cref="PoolSnapshot"/> and <c>op:list-sessions</c>'s per-session wire)
    /// so those telemetry paths never trigger a <c>LoadSession</c> on an unloaded session.
    /// Format-request paths must use <see cref="Snapshot"/> instead.
    /// </summary>
    public WorkspaceSnapshot? LastSnapshotOrNull
    {
        get
        {
            if (_isDisposed)
            {
                return null;
            }

            try
            {
                _stateLock
                    .EnterReadLock();

                try
                {
                    return _state is null
                        ? null
                        : CaptureLocked();
                }
                finally
                {
                    _stateLock
                        .ExitReadLock();
                }
            }
            catch (ObjectDisposedException)
            {
                return null;
            }
        }
    }

    internal int LoadCountForTesting { get; private set; }

    internal Action? OnAfterReadLockEnteredForTesting { get; set; }

    internal Action? OnBeforeLoadForTesting { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed
            = true;

        // Stop watcher events FIRST so they cannot try to take the write lock
        // during teardown. Then drain any in-flight writer by acquiring and
        // releasing the write lock once. If the drain waited on a writer that
        // was mid-LoadSession + EnsureWatcher, that writer may have just
        // installed a fresh _watcher — dispose it too. Then dispose the lock.
        _watcher
            ?.Dispose();

        try
        {
            _stateLock
                .EnterWriteLock();

            _stateLock
                .ExitWriteLock();
        }
        catch (ObjectDisposedException)
        {
            // Defensive — already racing with another Dispose.
        }

        // Catch any watcher installed by the in-flight writer the drain waited on.
        _watcher
            ?.Dispose();

        _stateLock
            .Dispose();
    }

    /// <summary>
    /// Drops the cached workspace state so the next <see cref="Snapshot"/> call
    /// performs a full reload. The escape hatch for state changes that the mtime
    /// tracker and FSW do not catch (e.g. a sibling <c>.cs</c> content change, which is
    /// intentionally not auto-invalidated — see <see cref="IsWatchedExtension"/> / #181);
    /// this method remains the manual <c>op:reload</c> path. Idempotent on an
    /// already-empty session; safe to call from the daemon's <c>op:reload</c> handler.
    /// </summary>
    public void Invalidate()
    {
        ObjectDisposedException
            .ThrowIf(
                _isDisposed,
                this);

        _stateLock
            .EnterWriteLock();

        try
        {
            _state
                = null;
        }
        finally
        {
            _stateLock
                .ExitWriteLock();
        }
    }

    // Test hooks. Production code never sets these — set only from
    // Csf.Daemon.Tests via internalsVisibleTo. Used to:
    //   - Count LoadSession invocations (LoadCountForTesting).
    //   - Block inside LoadSession after entering the write lock
    //     (OnBeforeLoadForTesting) — drives the FSW-during-load test
    //     and the Dispose-during-snapshot test (Task 9 Tests 4 + 5).
    //   - Run a side-effect inside Snapshot after entering the read lock
    //     (OnAfterReadLockEnteredForTesting) — drives the no-recursion
    //     test (Task 9 Test 6).
    //   - Drive the FSW path directly without needing the OS to fire an
    //     inotify event (InvokeWatcherCallbackForTesting) — keeps the
    //     FSW-during-load test deterministic on every platform.
    internal void InvokeWatcherCallbackForTesting()
        => TryInvalidateFromWatcher();

    /// <summary>
    /// Captures the session's loaded state as an immutable <see cref="WorkspaceSnapshot"/>.
    /// On a stale or null session, upgrades to a write lock, double-checks (another writer
    /// may have loaded first), runs <c>LoadSession</c> if still stale, then captures.
    /// The returned snapshot is independent of the session — callers carry it through the
    /// rest of their format request without holding any lock. A subsequent <see cref="Invalidate"/>
    /// or FSW invalidation does not affect snapshots already in flight; their immutable view
    /// remains coherent for the request that captured them.
    /// </summary>
    public WorkspaceSnapshot Snapshot()
    {
        ObjectDisposedException
            .ThrowIf(
                _isDisposed,
                this);

        _stateLock
            .EnterReadLock();

        try
        {
            OnAfterReadLockEnteredForTesting
                ?.Invoke();

            if (IsFreshLocked())
            {
                return CaptureLocked();
            }
        }
        finally
        {
            _stateLock
                .ExitReadLock();
        }

        _stateLock
            .EnterWriteLock();

        try
        {
            if (!IsFreshLocked())
            {
                LoadSession();

                EnsureWatcher();
            }

            return CaptureLocked();
        }
        finally
        {
            _stateLock
                .ExitWriteLock();
        }
    }

    private bool IsFreshLocked()
        => _state is not null
            && !AnyTrackedFileChanged(
                _state);

    private static bool AnyTrackedFileChanged(
        SessionState state)
    {
        // `snapshotMtime` is the file's mtime AT LOAD TIME (recorded in
        // TrackedFileMtimes). Distinguished from SessionState.LoadedAt (the wall-clock
        // load instant), which has different semantics — never use one for the other.
        foreach (var (path, snapshotMtime) in state.TrackedFileMtimes)
        {
            if (!File
                .Exists(
                    path))
            {
                continue;
            }

            var currentMtime
                = File
                    .GetLastWriteTimeUtc(
                        path);

            if (currentMtime > snapshotMtime)
            {
                return true;
            }
        }

        return false;
    }

    private WorkspaceSnapshot CaptureLocked()
    {
        var sessionState
            = _state!;

        return new WorkspaceSnapshot(
            CsfConfigResolver: sessionState.CsfConfigResolver,
            LoadedAt: sessionState.LoadedAt,
            TrackedFileCount: sessionState
                .TrackedFileMtimes
                .Count,
            WorkspaceFingerprint: sessionState.WorkspaceFingerprint,
            WorkspaceModel: sessionState.WorkspaceModel);
    }

    private void LoadSession()
    {
        OnBeforeLoadForTesting
            ?.Invoke();

        List<string> formattingScope
            = new()
            {
                _workspaceRoot
            };

        // A load of its own reads every project from disk (RunScope), not as an earlier load saw it.
        LoadResult loadResult;

        using (RunScope.Begin())
        {
            loadResult
                = ProjectLoader
                    .Load(
                        formattingScope);
        }

        var workspaceModel
            = loadResult
                .Model;

        var csfConfigResolver
            = CsfConfigResolver
                .ForScope(
                    formattingScope);

        var trackedFiles
            = CollectTrackedFiles(
                workspaceModel);

        // Compute the fingerprint ONCE at load time. The daemon's warm path then
        // reads the cached value per request instead of re-walking every syntax
        // tree on every format call (the prior shape — closes #185).
        //
        // Gate on full soundness: a fingerprint is published only when every loaded
        // project is Sound. Degraded/Failed projects publish null fingerprint so
        // FormatRunner refuses to cache for any future CrossFile rule rather than
        // caching with a fingerprint that omits the failed projects (#183).
        var workspaceFingerprint
            = workspaceModel is null
                || !workspaceModel
                    .IsFullySound
                ? null
                : Csf
                    .Workspace
                    .WorkspaceFingerprint
                    .Compute(
                        workspaceModel.AllFileEntries());

        LoadCountForTesting++;

        _state
            = new SessionState(
                csfConfigResolver,
                DateTimeOffset.UtcNow,
                trackedFiles,
                workspaceFingerprint,
                workspaceModel);
    }

    // Collects the files to track for mtime-based invalidation:
    // .editorconfig files and project (.csproj) files.
    // These are the file types whose changes require a full workspace reload.
    private Dictionary<string, DateTime> CollectTrackedFiles(
        WorkspaceModel? workspaceModel)
    {
        Dictionary<string, DateTime> trackedFiles
            = new(
                StringComparer.Ordinal);

        CollectEditorConfigFiles(
            trackedFiles,
            _workspaceRoot);

        CollectProjectFiles(
            trackedFiles,
            workspaceModel);

        return trackedFiles;
    }

    // Finds .editorconfig files under the workspace root and records their mtimes.
    private static void CollectEditorConfigFiles(
        Dictionary<string, DateTime> trackedFiles,
        string workspaceRoot)
    {
        try
        {
            foreach (var editorConfigPath in Directory
                    .EnumerateFiles(
                        workspaceRoot,
                        ".editorconfig",
                        SearchOption.AllDirectories))
            {
                var absolutePath
                    = Path
                        .GetFullPath(
                            editorConfigPath);

                trackedFiles[absolutePath]
                    = File
                        .GetLastWriteTimeUtc(
                            absolutePath);
            }
        }
        catch (Exception exception)
        when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort: a scan failure means we won't track those files,
            // but won't crash the daemon either.
        }
    }

    // Collects project file paths from the loaded workspace and records their mtimes.
    private static void CollectProjectFiles(
        Dictionary<string, DateTime> trackedFiles,
        WorkspaceModel? workspaceModel)
    {
        if (workspaceModel is null)
        {
            return;
        }

        foreach (var outcome in workspaceModel
                .Outcomes)
        {
            var projectFilePath
                = outcome
                    .Project
                    .ProjectFilePath;

            if (!File
                .Exists(
                    projectFilePath))
            {
                continue;
            }

            trackedFiles[projectFilePath]
                = File
                    .GetLastWriteTimeUtc(
                        projectFilePath);
        }
    }

    private void EnsureWatcher()
    {
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            _watcher
                = new FileSystemWatcher(
                    _workspaceRoot)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter
                        = NotifyFilters.FileName
                            | NotifyFilters.LastWrite
                            | NotifyFilters.Size,
                };

            _watcher
                .Changed
                += OnWatchedFileEvent;

            _watcher
                .Created
                += OnWatchedFileEvent;

            _watcher
                .Deleted
                += OnWatchedFileEvent;

            _watcher
                .Renamed
                += OnWatchedFileEvent;

            _watcher
                .Error
                += OnWatcherError;

            _watcher
                .EnableRaisingEvents
                = true;
        }
        catch (Exception exception)
        when (exception is IOException
            or System.PlatformNotSupportedException
            or UnauthorizedAccessException)
        {
            // Watcher startup failed — most likely an inotify exhaustion on Linux,
            // an unsupported filesystem, or insufficient permissions on the workspace
            // root. The mtime poll inside Snapshot remains as the fallback path;
            // the daemon stays correct, just less reactive.
            _watcher
                ?.Dispose();

            _watcher
                = null;
        }
    }

    private void OnWatchedFileEvent(
        object sender,
        FileSystemEventArgs eventArgs)
    {
        if (!IsWatchedExtension(
            eventArgs.Name))
        {
            return;
        }

        TryInvalidateFromWatcher();
    }

    // Watched file extensions — ONLY the files whose change requires a full workspace
    // reload, matching the mtime-poll set (CollectTrackedFiles) and the class <remarks>:
    //   .csproj      — any project edit invalidates the loaded compilation.
    //   .editorconfig — per-file resolved options change with the config.
    //
    // .cs is deliberately NOT watched. The daemon FORMAT flow has the CLIENT write the
    // formatted .cs back to disk (Program.WriteDaemonTextAsync → SourceFileWriter), and
    // this watcher observes the whole tree (IncludeSubdirectories=true). Watching .cs
    // therefore turns one `csf <repo>` batch into hundreds/thousands of self-inflicted
    // Changed events, each dropping _state and forcing Snapshot() to reload the whole
    // workspace mid-batch — a reload storm that made warm slower than cold on large
    // workspaces. A sibling .cs content change does not affect another file's output
    // today regardless: single-file formatting re-binds the current tree via
    // SemanticModelProvider.ForSingleTree against the cached compilation per request.
    //
    // #181: csf has no cross-file rules yet (deferred until the first one lands). When a
    // CrossFile rule arrives, reinstate SMARTER .cs invalidation here — debounced and/or
    // incremental (re-bind only the changed trees), NEVER the old reload-storm shape.
    private static bool IsWatchedExtension(
        string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return false;
        }

        var fileName
            = Path
                .GetFileName(
                    relativePath);

        if (string.Equals(fileName, ".editorconfig", StringComparison.Ordinal))
        {
            return true;
        }

        return relativePath
            .EndsWith(
                ".csproj",
                StringComparison.OrdinalIgnoreCase);
    }

    private void OnWatcherError(
        object sender,
        ErrorEventArgs eventArgs)
    {
        // A watcher error (typically inotify buffer-overrun on Linux when many events
        // fire faster than we can drain them) means we may have lost events. Invalidate
        // conservatively so the next request reloads and re-syncs.
        TryInvalidateFromWatcher();
    }

    private void TryInvalidateFromWatcher()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            _stateLock
                .EnterWriteLock();

            try
            {
                if (_isDisposed)
                {
                    return;
                }

                _state
                    = null;
            }
            finally
            {
                _stateLock
                    .ExitWriteLock();
            }
        }
        catch (ObjectDisposedException)
        {
            // Race with Dispose — the lock was torn down between our outer
            // _disposed check and EnterWriteLock. Treat as a benign no-op; the
            // next session lifecycle owns this.
        }
    }

    /// <summary>
    /// Internal state snapshot of a loaded session. Immutable after creation;
    /// replaced entirely on reload.
    /// </summary>
    private sealed class SessionState(
        CsfConfigResolver csfConfigResolver,
        DateTimeOffset loadedAt,
        Dictionary<string, DateTime> trackedFileMtimes,
        string? workspaceFingerprint,
        WorkspaceModel? workspaceModel)
    {
        public CsfConfigResolver CsfConfigResolver { get; }
            = csfConfigResolver;

        public DateTimeOffset LoadedAt { get; }
            = loadedAt;

        public Dictionary<string, DateTime> TrackedFileMtimes { get; }
            = trackedFileMtimes;

        public string? WorkspaceFingerprint { get; }
            = workspaceFingerprint;

        public WorkspaceModel? WorkspaceModel { get; }
            = workspaceModel;
    }
}
