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
///   <item>When the workspace cannot be loaded (no project files, restore failure)
///   the session falls back to file-only mode (null <see cref="WorkspaceModel"/>).</item>
/// </list>
/// </para>
/// <para>
/// Thread safety: Phase 2 is single-connection-at-a-time (one request served
/// at a time). Phase 4 adds a reader/writer lock for concurrent requests.
/// </para>
/// </summary>
public sealed class WorkspaceSession
    : IDisposable
{
    private readonly string _workspaceRoot;

    // Null until first format request (lazy load) or after a reload that found
    // no projects (file-only mode — no LoadResult to hold).
    private SessionState? _state;

    // Eagerly drops _state when a watched file changes — covers cases the mtime-poll
    // path doesn't (new files appearing in subdirs, including .editorconfig). Null on
    // platforms where the watcher fails to start (the mtime poll on EnsureFresh stays
    // as the unconditional fallback). Created lazily on the first load so the FSW
    // doesn't start watching until the session is actually used.
    private FileSystemWatcher? _watcher;

    private bool _disposed;

    private readonly ReaderWriterLockSlim _stateLock
        = new(
            LockRecursionPolicy.NoRecursion);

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

    internal int LoadCountForTesting { get; private set; }

    internal Action? OnAfterReadLockEnteredForTesting { get; set; }

    internal Action? OnBeforeLoadForTesting { get; set; }

    /// <summary>
    /// Initializes the session for the given <paramref name="workspaceRoot"/>.
    /// The workspace is loaded lazily on the first call to <see cref="EnsureFresh"/>.
    /// </summary>
    public WorkspaceSession(
        string workspaceRoot)
        => _workspaceRoot
            = Path.GetFullPath(
                workspaceRoot);

    /// <summary>
    /// Peek at the underlying <c>SessionState</c>'s <c>LoadedAt</c> without forcing a load.
    /// Returns null on an unloaded session. Used by <see cref="WorkspaceSessionPool"/> eviction
    /// telemetry to populate <see cref="EvictionEvent.LoadedAt"/> without triggering a full
    /// <c>LoadSession</c> on a session that is being evicted. Format-request paths must use
    /// <see cref="Snapshot"/> instead — this peek is intentionally for telemetry only.
    /// </summary>
    public DateTimeOffset? LastLoadedAtOrNull
    {
        get
        {
            if (_disposed)
            {
                return null;
            }

            try
            {
                _stateLock
                    .EnterReadLock();

                try
                {
                    return _state?.LoadedAt;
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
            if (_disposed)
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

    /// <summary>
    /// The ISO-8601 time the workspace was last loaded, or null when not yet loaded.
    /// Exposed for the ping response so clients can see how fresh the session is.
    /// </summary>
    public string? LoadedAt
        => _state?.LoadedAt.ToString("o");

    /// <summary>
    /// The number of tracked source files (project + editorconfig files whose mtimes
    /// are monitored for invalidation). Exposed for the ping response.
    /// </summary>
    public int TrackedFileCount
        => _state?.TrackedFileMtimes.Count ?? 0;

    /// <summary>
    /// The active <see cref="WorkspaceModel"/> (null when in file-only mode).
    /// Call <see cref="EnsureFresh"/> before reading this.
    /// </summary>
    public WorkspaceModel? WorkspaceModel
        => _state?.WorkspaceModel;

    /// <summary>
    /// The SHA1 fingerprint of the workspace's input file set, captured once at
    /// load time so each warm format request can read it without re-walking every
    /// syntax tree. Null in file-only mode (no workspace), or when no session has
    /// been loaded yet. <see cref="DaemonFormatter"/> reads this and forwards it
    /// to <see cref="SemanticModelProvider.SetActiveWorkspace"/>.
    /// </summary>
    public string? WorkspaceFingerprint
        => _state?.WorkspaceFingerprint;

    /// <summary>
    /// The config resolver for the workspace scope (never null after <see cref="EnsureFresh"/>).
    /// </summary>
    public CsfConfigResolver? CsfConfigResolver
        => _state?.CsfConfigResolver;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed
            = true;

        // Stop watcher events FIRST so they cannot try to take the write lock
        // during teardown. Then drain any in-flight writer by acquiring and
        // releasing the write lock once. Then dispose the lock itself.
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

        _stateLock
            .Dispose();
    }

    /// <summary>
    /// Drops the cached workspace state so the next <see cref="EnsureFresh"/> call
    /// performs a full reload. The escape hatch for sibling-<c>.cs</c>-file changes
    /// that <see cref="IsSessionStale"/>'s mtime tracker does not catch yet (sibling
    /// tracking lands in Phase 3 — see issue #154). Idempotent on an already-empty
    /// session; safe to call from the daemon's <c>op:reload</c> handler.
    /// </summary>
    public void Invalidate()
    {
        ObjectDisposedException.ThrowIf(
            _disposed,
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
        ObjectDisposedException.ThrowIf(
            _disposed,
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

    /// <summary>
    /// Ensures the session is loaded and fresh. Loads the workspace on first call;
    /// reloads when any .editorconfig or project file has changed since the last load.
    /// Also (re)starts the file-system watcher that pro-actively drops <c>_state</c>
    /// on .cs/.csproj/.editorconfig changes anywhere in the workspace — covers the
    /// new-file-in-subdir case the mtime poll cannot detect. The mtime poll stays as
    /// the unconditional fallback (per <see cref="IsSessionStale"/>) for platforms
    /// where the watcher fails to start, and for buffered-event drops on heavy load.
    /// Must be called before accessing <see cref="WorkspaceModel"/> or
    /// <see cref="CsfConfigResolver"/> on each format request.
    /// </summary>
    public void EnsureFresh()
    {
        ObjectDisposedException.ThrowIf(
            _disposed,
            this);

        if (_state is null)
        {
            LoadSession();
            EnsureWatcher();

            return;
        }

        if (IsSessionStale())
        {
            LoadSession();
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
                    NotifyFilter = NotifyFilters.FileName
                        | NotifyFilters.LastWrite
                        | NotifyFilters.Size,
                };

            _watcher.Changed += OnWatchedFileEvent;
            _watcher.Created += OnWatchedFileEvent;
            _watcher.Deleted += OnWatchedFileEvent;
            _watcher.Renamed += OnWatchedFileEvent;
            _watcher.Error += OnWatcherError;

            _watcher.EnableRaisingEvents
                = true;
        }
        catch (Exception exception)
        when (exception is IOException or System.PlatformNotSupportedException or UnauthorizedAccessException)
        {
            // Watcher startup failed — most likely an inotify exhaustion on Linux,
            // an unsupported filesystem, or insufficient permissions on the workspace
            // root. The mtime poll on every EnsureFresh remains as the fallback path;
            // the daemon stays correct, just less reactive.
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    private void OnWatchedFileEvent(
        object sender,
        FileSystemEventArgs eventArgs)
    {
        if (!IsWatchedExtension(eventArgs.Name))
        {
            return;
        }

        TryInvalidateFromWatcher();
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
        if (_disposed)
        {
            return;
        }

        try
        {
            _stateLock
                .EnterWriteLock();

            try
            {
                if (_disposed)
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

    // Tracked file extensions: .cs (siblings whose content changes can affect a
    // cross-file rule's output), .csproj (any project edit invalidates the workspace),
    // .editorconfig (per-file resolved options change with the config).
    private static bool IsWatchedExtension(
        string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return false;
        }

        var fileName
            = Path.GetFileName(
                relativePath);

        if (string.Equals(
            fileName,
            ".editorconfig",
            StringComparison.Ordinal))
        {
            return true;
        }

        return relativePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            || relativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
    }

    private void LoadSession()
    {
        OnBeforeLoadForTesting
            ?.Invoke();

        var formattingScope
            = new List<string>
            {
                _workspaceRoot
            };

        var loadResult
            = ProjectLoader.Load(
                formattingScope);

        var workspaceModel
            = loadResult.Model;

        var csfConfigResolver
            = CsfConfigResolver.ForScope(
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
            = workspaceModel is null || !workspaceModel.IsFullySound
                ? null
                : Csf.Workspace.WorkspaceFingerprint.Compute(
                    workspaceModel
                        .AllFileEntries());

        LoadCountForTesting++;

        _state
            = new SessionState(
                csfConfigResolver,
                DateTimeOffset.UtcNow,
                trackedFiles,
                workspaceFingerprint,
                workspaceModel);
    }

    private WorkspaceSnapshot CaptureLocked()
    {
        var state
            = _state!;

        return new WorkspaceSnapshot(
            CsfConfigResolver: state
                .CsfConfigResolver,
            LoadedAt: state
                .LoadedAt,
            TrackedFileCount: state
                .TrackedFileMtimes
                .Count,
            WorkspaceFingerprint: state
                .WorkspaceFingerprint,
            WorkspaceModel: state
                .WorkspaceModel);
    }

    private bool IsFreshLocked()
        => _state is not null
            && !AnyTrackedFileChanged(
                _state);

    private bool IsSessionStale()
        => _state is not null
            && AnyTrackedFileChanged(_state);

    private static bool AnyTrackedFileChanged(
        SessionState state)
    {
        // `snapshotMtime` is the file's mtime AT LOAD TIME (recorded in
        // TrackedFileMtimes). Distinguished from SessionState.LoadedAt (the wall-clock
        // load instant), which has different semantics — never use one for the other.
        foreach (var(path, snapshotMtime) in state.TrackedFileMtimes)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var currentMtime
                = File.GetLastWriteTimeUtc(
                    path);

            if (currentMtime > snapshotMtime)
            {
                return true;
            }
        }

        return false;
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
            _workspaceRoot,
            trackedFiles);

        CollectProjectFiles(
            workspaceModel,
            trackedFiles);

        return trackedFiles;
    }

    // Finds .editorconfig files under the workspace root and records their mtimes.
    private static void CollectEditorConfigFiles(
        string workspaceRoot,
        Dictionary<string, DateTime> trackedFiles)
    {
        try
        {
            foreach (var editorConfigPath in Directory.EnumerateFiles(
                workspaceRoot,
                ".editorconfig",
                SearchOption.AllDirectories))
            {
                var absolutePath
                    = Path.GetFullPath(
                        editorConfigPath);

                trackedFiles[absolutePath]
                    = File.GetLastWriteTimeUtc(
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
        WorkspaceModel? workspaceModel,
        Dictionary<string, DateTime> trackedFiles)
    {
        if (workspaceModel is null)
        {
            return;
        }

        foreach (var outcome in workspaceModel.Outcomes)
        {
            var projectFilePath
                = outcome
                    .Project
                    .ProjectFilePath;

            if (!File.Exists(projectFilePath))
            {
                continue;
            }

            trackedFiles[projectFilePath]
                = File.GetLastWriteTimeUtc(
                    projectFilePath);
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
