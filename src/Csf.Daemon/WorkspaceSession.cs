using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Daemon;

/// <summary>
/// A warm workspace the daemon keeps between runs: a solution's compilations, loaded once and
/// kept fresh. A run takes its model through <see cref="Use"/>, which first checks everything
/// the model was built from against the disk and the run:
/// <list type="bullet">
///   <item>A changed project input reloads the whole workspace: the project files, the
///   solution, the <c>.props</c>, <c>.targets</c>, <c>global.json</c>, <c>packages.lock.json</c>
///   and <c>.editorconfig</c> files under the project folders, <c>obj/project.assets.json</c>,
///   and <c>Directory.Build.*</c>, <c>Directory.Packages.props</c>, <c>global.json</c> and
///   <c>.editorconfig</c> in every folder above a project, tracked even where absent so
///   that one appearing is seen. So does a changed project set, a changed environment
///   (MSBuild reads properties from it), and a source file added or removed under the
///   project folders.</item>
///   <item>A changed source file has its tree parsed again and the compilations that hold
///   it rebuilt (<see cref="WorkspaceModel.WithRewrittenFiles"/>); nothing else moves.</item>
///   <item>Otherwise the model is used as it is.</item>
/// </list>
/// The run's own writes are seen by the next run's check. Files are compared by their
/// last-write time and length, taken before the load or the read that they vouch for (the
/// file system's time has a granularity: an edit of the same length within it goes unseen).
/// </summary>
/// <remarks>
/// The model's <see cref="WorkspaceModel.FormattingScope"/> is the scope of the use that loaded
/// it; nothing reads it, and the model depends on the scope only through the solution it
/// locates, so runs over different scopes of one solution share the same instance (the
/// pre-pass cache keys on that identity).
/// <para>
/// Thread safety: a reader/writer lock. Uses that find the state fresh capture it under a read
/// lock; a load, a refresh, <see cref="Invalidate"/> and the watcher take the write lock.
/// Snapshots are immutable and survive later invalidations.
/// </para>
/// </remarks>
public sealed class WorkspaceSession
    : IDisposable
{
    // The most watchers one session starts: a solution folder covers its projects, a
    // scope with many project folders and no solution relies on the per-use check alone.
    private const int MaxWatchers
        = 8;

    // A refresh over more files than this, and more than half the sources, loads instead:
    // the fold re-parses them one by one where the loader parses in parallel.
    private const int RefreshLimit
        = 256;

    // The files MSBuild reads from a project's folder and every folder above it.
    private static readonly string[] AncestorInputNames =
    [
        ".editorconfig",
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
        "global.json",
    ];

    // Folders a walk of the workspace never enters: build output, package caches, and hidden
    // folders such as .git.
    private static readonly HashSet<string> SkippedFolderNames
        = new(
            StringComparer.OrdinalIgnoreCase)
        {
            "bin",
            "node_modules",
            "obj",
        };

    // Environment variables a shell changes between two commands that mean nothing to a build.
    private static readonly HashSet<string> VolatileEnvironmentNames
        = new(
            StringComparer.Ordinal)
        {
            "_",
            "COLUMNS",
            "CSF_NO_DAEMON",
            "LINES",
            "OLDPWD",
            "PWD",
            "SHLVL",
        };

    // What runs keep between uses of this session: the pre-pass entries, keyed by the model
    // and compilation instances, which a load or a refresh replaces; and the files found
    // clean, keyed by their inputs, which a load clears (a refresh keeps the instances
    // outside the cone of the edit, and their files' entries with them).
    private readonly WorkspaceAnalysisCache _analyses
        = new();

    // Why the state was dropped (by the watcher, or on request), for the next load to say.
    private string? _invalidationReason;

    private bool _isDisposed;

    private readonly string _key;

    private readonly IReadOnlyList<string> _seedScope;

    // Null until first use, or after an invalidation.
    private SessionState? _state;

    private readonly ReaderWriterLockSlim _stateLock
        = new(
            LockRecursionPolicy.NoRecursion);

    private long _version;

    // Drop the state as soon as a project input changes under a project folder, so a use
    // between the change and the next check reloads; the per-use check is the ground truth
    // and stands alone where a watcher cannot start.
    private readonly List<FileSystemWatcher> _watchers
        = new();

    // The folder a session over a folder stands for (the pre-solution shape, kept for the
    // admin path's tests): it must exist, and is watched and walked.
    private readonly string? _workspaceRoot;

    /// <summary>
    /// A session over a folder, loaded as a run naming the folder would be, on first use.
    /// </summary>
    public WorkspaceSession(
        string workspaceRoot)
    {
        _workspaceRoot
            = Path
                .GetFullPath(
                    workspaceRoot);

        _key
            = _workspaceRoot;

        _seedScope =
        [
            _workspaceRoot
        ];
    }

    /// <summary>
    /// A session for the solution <paramref name="key"/> names (<see cref="WorkspaceSessionKey"/>),
    /// loaded on first use for the files of that use; <paramref name="seedScope"/> is what a
    /// use with no files of its own (<see cref="Snapshot"/>) loads for.
    /// </summary>
    public WorkspaceSession(
        string key,
        IReadOnlyList<string> seedScope)
    {
        _key
            = key;

        _seedScope
            = seedScope;
    }

    internal bool IsDisposedForTesting
        => _isDisposed;

    /// <summary>What the session is keyed by in the pool.</summary>
    public string Key
        => _key;

    /// <summary>
    /// When the session last loaded, without forcing a load: null on an unloaded or disposed
    /// session. For eviction telemetry and tests; runs use <see cref="Use"/>.
    /// </summary>
    public DateTimeOffset? LastLoadedAtOrNull
    {
        get
        {
            if (_isDisposed)
            {
                return null;
            }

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
    }

    /// <summary>
    /// The loaded state as an immutable <see cref="WorkspaceSnapshot"/>, without forcing a load:
    /// null on an unloaded or disposed session. For the pool's telemetry (<c>op:ping</c>,
    /// <c>op:list-sessions</c>); runs use <see cref="Use"/>.
    /// </summary>
    public WorkspaceSnapshot? LastSnapshotOrNull
    {
        get
        {
            if (_isDisposed)
            {
                return null;
            }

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
    }

    internal int LoadCountForTesting { get; private set; }

    internal Action? OnAfterReadLockEnteredForTesting { get; set; }

    internal Action? OnBeforeLoadForTesting { get; set; }

    internal int RefreshCountForTesting { get; private set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed
            = true;

        // Stop watcher events first, so none tries the write lock during teardown; then
        // drain an in-flight writer by taking the write lock once. A writer the drain waited
        // on may have installed watchers: dispose them too. The lock itself is never disposed:
        // a ping or a watcher callback that passed its disposed check a moment ago may still
        // be entering it, and ReaderWriterLockSlim.Dispose throws under a holder or a waiter.
        // It owns no handle worth freeing early.
        DisposeWatchers();

        _stateLock
            .EnterWriteLock();

        _stateLock
            .ExitWriteLock();

        DisposeWatchers();
    }

    private void DisposeWatchers()
    {
        foreach (var watcher in _watchers)
        {
            watcher
                .Dispose();
        }

        _watchers
            .Clear();
    }

    /// <summary>
    /// Drops the loaded state, so the next use loads the workspace again: the manual
    /// <c>op:reload</c>. Idempotent on an empty session.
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

            _invalidationReason
                = "reload requested";
        }
        finally
        {
            _stateLock
                .ExitWriteLock();
        }
    }

    // Test hooks, set only from Csf.Daemon.Tests: count loads and refreshes, block inside a
    // load after the write lock is taken (the watcher-during-load and dispose-during-use
    // tests), run a side effect under the read lock (the no-recursion test), and drive the
    // watcher path without an OS event.
    internal void InvokeWatcherCallbackForTesting()
        => TryInvalidateFromWatcher(
            "a watched file changed");

    /// <summary>
    /// Whether <paramref name="path"/> names a file a load reads besides the sources: a
    /// project, solution, props or targets file, <c>global.json</c>, a lock or assets file,
    /// or an <c>.editorconfig</c>.
    /// </summary>
    public static bool IsProjectInput(
        string path)
    {
        var name
            = Path
                .GetFileName(
                    path);

        if (string
            .Equals(
                name,
                ".editorconfig",
                StringComparison.Ordinal)
            || string
                .Equals(
                    name,
                    "global.json",
                    StringComparison.OrdinalIgnoreCase)
            || string
                .Equals(
                    name,
                    "packages.lock.json",
                    StringComparison.OrdinalIgnoreCase)
            || string
                .Equals(
                    name,
                    "project.assets.json",
                    StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var extension
            = Path
                .GetExtension(
                    name);

        return extension
            .Equals(
                ".csproj",
                StringComparison.OrdinalIgnoreCase)
            || extension
                .Equals(
                    ".props",
                    StringComparison.OrdinalIgnoreCase)
            || extension
                .Equals(
                    ".targets",
                    StringComparison.OrdinalIgnoreCase)
            || extension
                .Equals(
                    ".sln",
                    StringComparison.OrdinalIgnoreCase)
            || extension
                .Equals(
                    ".slnx",
                    StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The session's state for a use with no files of its own: loads for the seed scope when
    /// needed, through <see cref="ProjectLoader.Load(IReadOnlyList{string})"/>, and captures it.
    /// </summary>
    public WorkspaceSnapshot Snapshot()
    {
        if (_workspaceRoot is not null
            && !Directory
                .Exists(
                    _workspaceRoot))
        {
            throw new ArgumentException(
                $"the workspace folder does not exist: {_workspaceRoot}");
        }

        return Use(
            _seedScope,
            ProjectLoader.Load,
            SolutionLocator
                .Locate(
                    _seedScope))
            .Snapshot;
    }

    /// <summary>
    /// The workspace for a run over <paramref name="formattingScope"/>, whose solution is
    /// <paramref name="solutionScope"/>: loaded through <paramref name="load"/> when the session
    /// is empty or anything the model was built from changed, refreshed when only source
    /// files changed, else as it is. The outcome says which.
    /// </summary>
    public WarmWorkspace Use(
        IReadOnlyList<string> formattingScope,
        Func<IReadOnlyList<string>, LoadResult> load,
        SolutionScope solutionScope)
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

            if (_state is { } state
                && Staleness
                    .Of(
                        solutionScope,
                        state)
                    .IsFresh)
            {
                return Outcome(
                    null,
                    0,
                    WorkspaceUse.Reused);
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
            var staleness
                = _state is null
                    ? Staleness
                        .Reload(
                            _invalidationReason
                                ?? "first use")
                    : Staleness
                        .Of(
                            solutionScope,
                            _state);

            if (staleness
                .IsFresh)
            {
                return Outcome(
                    null,
                    0,
                    WorkspaceUse.Reused);
            }

            if (staleness
                .ReloadReason is null
                && Refresh(
                    _state!,
                    staleness
                        .ChangedSources))
            {
                return Outcome(
                    null,
                    staleness
                        .ChangedSources
                        .Count,
                    WorkspaceUse.Refreshed);
            }

            LoadSession(
                formattingScope,
                load,
                solutionScope);

            EnsureWatchers();

            return Outcome(
                staleness
                    .ReloadReason
                    ?? "a source file could not be read",
                0,
                WorkspaceUse.Loaded);
        }
        finally
        {
            _stateLock
                .ExitWriteLock();
        }
    }

    private WarmWorkspace Outcome(
        string? reason,
        int refreshedFileCount,
        WorkspaceUse use)
    {
        var snapshot
            = CaptureLocked();

        return new WarmWorkspace(
            Analyses: _analyses,
            LoadResult: snapshot
                .WorkspaceModel is { } workspaceModel
                ? new LoadResult(
                    workspaceModel)
                : LoadResult.FileOnly,
            Reason: reason,
            RefreshedFileCount: refreshedFileCount,
            Snapshot: snapshot,
            Use: use);
    }

    private WorkspaceSnapshot CaptureLocked()
    {
        var sessionState
            = _state!;

        return new WorkspaceSnapshot(
            LoadedAt: sessionState
                .LoadedAt,
            TrackedFileCount: sessionState
                .ProjectInputs
                .Count
                + sessionState
                    .Sources
                    .Count,
            Version: _version,
            WorkspaceModel: sessionState
                .WorkspaceModel);
    }

    // Parses the changed sources again into the model. False when one cannot be read: the
    // caller loads instead.
    private bool Refresh(
        SessionState state,
        IReadOnlyList<string> changedSources)
    {
        if (state
            .WorkspaceModel is null
            || changedSources.Count == 0)
        {
            return false;
        }

        Dictionary<string, string> texts
            = new(
                StringComparer.Ordinal);

        Dictionary<string, FileStamp> stamps
            = new(
                StringComparer.Ordinal);

        foreach (var path in changedSources)
        {
            // The stamp first: a write between it and the read is seen by the next check.
            if (FileStamp
                    .Of(
                        path) is not { } stamp)
            {
                return false;
            }

            try
            {
                texts[path]
                    = File
                        .ReadAllText(
                            path);
            }
            catch (Exception exception)
            when (exception is IOException
                or UnauthorizedAccessException)
            {
                return false;
            }

            stamps[path]
                = stamp;
        }

        state
            .WorkspaceModel
            = state
                .WorkspaceModel
                .WithRewrittenFiles(
                    texts);

        foreach (var (path, stamp) in stamps)
        {
            state
                .Sources[path]
                = stamp;
        }

        RefreshCountForTesting++;

        _version++;

        return true;
    }

    // Loads the workspace for the scope and records everything the check compares: the
    // stamps are taken BEFORE the load, so a file written during it reads as changed next
    // time; except the files the load writes itself (restore's assets and lock files), which
    // are stamped after it, or every first load would be followed by a second.
    private void LoadSession(
        IReadOnlyList<string> formattingScope,
        Func<IReadOnlyList<string>, LoadResult> load,
        SolutionScope solutionScope)
    {
        OnBeforeLoadForTesting
            ?.Invoke();

        var environment
            = CurrentEnvironment();

        var walkRoots
            = WalkRoots(
                solutionScope);

        var walked
            = Walk(
                walkRoots);

        var projectInputs
            = ProjectInputs(
                solutionScope,
                walked);

        // A load reads every project from disk as the run it serves does (RunScope); a load
        // outside a run, for an admin op, gets a scope of its own.
        LoadResult loadResult;

        using (RunScope.Active is null
            ? RunScope.Begin()
            : null)
        {
            loadResult
                = load(
                    formattingScope);
        }

        var workspaceModel
            = loadResult
                .Model;

        RestampRestoreOutputs(
            projectInputs,
            solutionScope);

        // Every compilation is new, so no clean file would be found again; the memo starts over.
        _analyses
            .CleanFiles
            .Clear();

        LoadCountForTesting++;

        _version++;

        _invalidationReason
            = null;

        _state
            = new SessionState(
                environment,
                DateTimeOffset.UtcNow,
                projectInputs,
                Sorted(
                    solutionScope
                        .ProjectPaths),
                Sources(
                    walked,
                    workspaceModel),
                walkRoots,
                walked
                    .Keys
                    .ToHashSet(
                        StringComparer.Ordinal),
                workspaceModel);
    }

    private static Dictionary<string, string> CurrentEnvironment()
    {
        Dictionary<string, string> environment
            = new(
                StringComparer.Ordinal);

        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry
                .Key is string name
                && !VolatileEnvironmentNames
                    .Contains(
                        name))
            {
                environment[name]
                    = entry.Value as string
                        ?? string.Empty;
            }
        }

        return environment;
    }

    // The folders a walk of the workspace covers: each project's folder, the solution's and
    // the session's own, without those inside another.
    private List<string> WalkRoots(
        SolutionScope solutionScope)
    {
        var candidates
            = solutionScope
                .ProjectPaths
                .Select(
                    projectPath => Path
                        .GetDirectoryName(
                            projectPath))
                .Append(
                    solutionScope
                        .SolutionPath is { } solutionPath
                        ? Path
                            .GetDirectoryName(
                                solutionPath)
                        : null)
                .Append(
                    _workspaceRoot)
                .OfType<string>()
                .Select(
                    Path.GetFullPath)
                .Distinct(
                    StringComparer.Ordinal)
                .OrderBy(
                    path => path
                        .Length)
                .ToList();

        List<string> roots
            = new();

        foreach (var candidate in candidates)
        {
            if (!roots
                .Any(
                    root => IsUnder(
                        candidate,
                        root)))
            {
                roots
                    .Add(
                        candidate);
            }
        }

        return roots;
    }

    private static bool IsUnder(
        string path,
        string root)
        => string
            .Equals(
                path,
                root,
                StringComparison.Ordinal)
            || path
                .StartsWith(
                    root
                        .TrimEnd(
                            Path.DirectorySeparatorChar)
                        + Path.DirectorySeparatorChar,
                    StringComparison.Ordinal);

    // Every source and project input under the roots, with its stamp: the set says what was
    // added or removed, the stamps what changed. Folders of build output, packages and hidden
    // folders are not entered, and no symbolic link is followed.
    private static Dictionary<string, FileStamp> Walk(
        IReadOnlyList<string> roots)
    {
        Dictionary<string, FileStamp> walked
            = new(
                StringComparer.Ordinal);

        Stack<string> pending
            = new(
                roots
                    .Where(
                        Directory.Exists));

        while (pending.Count > 0)
        {
            var folder
                = pending
                    .Pop();

            try
            {
                foreach (var subfolder in Directory
                    .EnumerateDirectories(
                        folder))
                {
                    if (IsWalkedFolder(
                        subfolder))
                    {
                        pending
                            .Push(
                                subfolder);
                    }
                }

                foreach (var file in Directory
                    .EnumerateFiles(
                        folder))
                {
                    if (IsWalkedFile(
                        file)
                        && FileStamp
                            .Of(
                                file) is { } stamp)
                    {
                        walked[file]
                            = stamp;
                    }
                }
            }
            catch (Exception exception)
            when (exception is IOException
                or UnauthorizedAccessException)
            {
                // A folder that went away or cannot be read: what it held is not tracked.
            }
        }

        return walked;
    }

    private static bool IsWalkedFolder(
        string folder)
    {
        var name
            = Path
                .GetFileName(
                    folder);

        if (name.Length == 0
            || name[0] == '.'
            || SkippedFolderNames
                .Contains(
                    name))
        {
            return false;
        }

        try
        {
            return (File.GetAttributes(folder) & FileAttributes.ReparsePoint)
                == 0;
        }
        catch (Exception exception)
        when (exception is IOException
            or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsWalkedFile(
        string file)
        => IsSourceFile(
            file)
            || IsProjectInput(
                file);

    private static bool IsSourceFile(
        string file)
        => file
            .EndsWith(
                ".cs",
                StringComparison.OrdinalIgnoreCase);

    // The project inputs with their stamps, null where absent: the project and solution
    // files, each project's assets and lock files, the inputs the walk found, and the
    // ancestor inputs of every project folder, present or not.
    private static Dictionary<string, FileStamp?> ProjectInputs(
        SolutionScope solutionScope,
        Dictionary<string, FileStamp> walked)
    {
        Dictionary<string, FileStamp?> inputs
            = new(
                StringComparer.Ordinal);

        foreach (var (path, stamp) in walked)
        {
            if (IsProjectInput(
                path))
            {
                inputs[path]
                    = stamp;
            }
        }

        if (solutionScope
                .SolutionPath is { } solutionPath)
        {
            Track(
                inputs,
                Path
                    .GetFullPath(
                        solutionPath));
        }

        foreach (var projectPath in solutionScope
            .ProjectPaths)
        {
            var fullProjectPath
                = Path
                    .GetFullPath(
                        projectPath);

            Track(
                inputs,
                fullProjectPath);

            var projectFolder
                = Path
                    .GetDirectoryName(
                        fullProjectPath)!;

            Track(
                inputs,
                Path
                    .Combine(
                        projectFolder,
                        "obj",
                        "project.assets.json"));

            Track(
                inputs,
                Path
                    .Combine(
                        projectFolder,
                        "packages.lock.json"));

            foreach (var ancestor in DirectoryWalk
                .Ancestors(
                    projectFolder))
            {
                foreach (var name in AncestorInputNames)
                {
                    Track(
                        inputs,
                        Path
                            .Combine(
                                ancestor,
                                name));
                }
            }
        }

        return inputs;
    }

    private static void Track(
        Dictionary<string, FileStamp?> inputs,
        string path)
    {
        if (!inputs
            .ContainsKey(
                path))
        {
            inputs[path]
                = FileStamp
                    .Of(
                        path);
        }
    }

    // The files `dotnet restore` writes, as they are once the load has run it.
    private static void RestampRestoreOutputs(
        Dictionary<string, FileStamp?> inputs,
        SolutionScope solutionScope)
    {
        foreach (var projectPath in solutionScope
            .ProjectPaths)
        {
            var projectFolder
                = Path
                    .GetDirectoryName(
                        Path
                            .GetFullPath(
                                projectPath))!;

            foreach (var path in new[]
                {
                    Path
                        .Combine(
                            projectFolder,
                            "obj",
                            "project.assets.json"),
                    Path
                        .Combine(
                            projectFolder,
                            "packages.lock.json"),
                })
            {
                inputs[path]
                    = FileStamp
                        .Of(
                            path);
            }
        }
    }

    private static List<string> Sorted(
        IReadOnlyList<string> paths)
        => paths
            .Select(
                Path.GetFullPath)
            .Order(
                StringComparer.Ordinal)
            .ToList();

    // Every source the model holds, with the stamp the walk took before the load where it
    // has one (a source outside the walked folders, linked or generated, is stamped now).
    private static Dictionary<string, FileStamp> Sources(
        Dictionary<string, FileStamp> walked,
        WorkspaceModel? workspaceModel)
    {
        Dictionary<string, FileStamp> sources
            = new(
                StringComparer.Ordinal);

        if (workspaceModel is null)
        {
            return sources;
        }

        var paths
            = workspaceModel
                .Universe
                .Concat(
                    workspaceModel
                        .Compilations
                        .SelectMany(
                            projectCompilation => projectCompilation
                                .Compilation
                                .SyntaxTrees
                                .Select(
                                    syntaxTree => syntaxTree
                                        .FilePath)))
                .Where(
                    path => path.Length > 0)
                .Distinct(
                    StringComparer.Ordinal);

        foreach (var path in paths)
        {
            if (walked
                .TryGetValue(
                    path,
                    out var walkedStamp))
            {
                sources[path]
                    = walkedStamp;
            }
            else if (FileStamp
                    .Of(
                        path) is { } stamp)
            {
                sources[path]
                    = stamp;
            }
        }

        return sources;
    }

    private void EnsureWatchers()
    {
        if (_watchers.Count > 0
            || _state is null
            || _state.WalkRoots.Count > MaxWatchers)
        {
            return;
        }

        foreach (var root in _state
            .WalkRoots)
        {
            if (!Directory
                .Exists(
                    root))
            {
                continue;
            }

            try
            {
                FileSystemWatcher watcher
                    = new(
                        root)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter
                            = NotifyFilters.FileName
                                | NotifyFilters.LastWrite
                                | NotifyFilters.Size,
                    };

                watcher
                    .Changed
                    += OnWatchedFileEvent;

                watcher
                    .Created
                    += OnWatchedFileEvent;

                watcher
                    .Deleted
                    += OnWatchedFileEvent;

                watcher
                    .Renamed
                    += OnWatchedFileEvent;

                watcher
                    .Error
                    += OnWatcherError;

                watcher
                    .EnableRaisingEvents
                    = true;

                _watchers
                    .Add(
                        watcher);
            }
            catch (Exception exception)
            when (exception is IOException
                or PlatformNotSupportedException
                or UnauthorizedAccessException)
            {
                // No watches left (inotify), an unsupported file system, or no permission:
                // the per-use check stands alone, and the session is as correct.
            }
        }
    }

    private void OnWatchedFileEvent(
        object sender,
        FileSystemEventArgs eventArgs)
    {
        if (!IsWatchedPath(
            eventArgs
                .Name))
        {
            return;
        }

        TryInvalidateFromWatcher(
            $"{eventArgs.FullPath} changed");
    }

    // The watcher reacts to project inputs alone. A source edit is folded into the model by
    // the next use's check, and runs write sources back by the hundred: dropping the state
    // on each would load the workspace again and again, mid-run.
    private static bool IsWatchedPath(
        string? relativePath)
        => !string
            .IsNullOrEmpty(
                relativePath)
            && IsProjectInput(
                relativePath);

    private void OnWatcherError(
        object sender,
        ErrorEventArgs eventArgs)
    {
        // Events may be lost (an overrun inotify buffer): the next use loads again.
        TryInvalidateFromWatcher(
            "watcher events were lost");
    }

    private void TryInvalidateFromWatcher(
        string reason)
    {
        if (_isDisposed)
        {
            return;
        }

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

            _invalidationReason
                = reason;
        }
        finally
        {
            _stateLock
                .ExitWriteLock();
        }
    }

    private static bool SameEnvironment(
        IReadOnlyDictionary<string, string> recorded,
        IReadOnlyDictionary<string, string> current)
    {
        if (recorded.Count != current.Count)
        {
            return false;
        }

        foreach (var (name, value) in recorded)
        {
            if (!current
                .TryGetValue(
                    name,
                    out var currentValue)
                || !string
                    .Equals(
                        value,
                        currentValue,
                        StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A file's last-write time and length, the stamp the session compares; null for a file
    /// that is not there.
    /// </summary>
    internal readonly record struct FileStamp(
        long LastWriteTicks,
        long Length)
    {
        public static FileStamp? Of(
            string path)
        {
            try
            {
                FileInfo fileInfo
                    = new(
                        path);

                return fileInfo
                    .Exists
                    ? new FileStamp(
                        fileInfo
                            .LastWriteTimeUtc
                            .Ticks,
                        fileInfo
                            .Length)
                    : null;
            }
            catch (Exception exception)
            when (exception is IOException
                or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    // The loaded state and everything the check compares it against. Replaced on a load;
    // a refresh swaps the model and the stamps of the sources it parsed again.
    private sealed class SessionState(
        Dictionary<string, string> environment,
        DateTimeOffset loadedAt,
        Dictionary<string, FileStamp?> projectInputs,
        List<string> projectPaths,
        Dictionary<string, FileStamp> sources,
        IReadOnlyList<string> walkRoots,
        HashSet<string> walkedFiles,
        WorkspaceModel? workspaceModel)
    {
        public Dictionary<string, string> Environment { get; }
            = environment;

        public DateTimeOffset LoadedAt { get; }
            = loadedAt;

        public Dictionary<string, FileStamp?> ProjectInputs { get; }
            = projectInputs;

        public List<string> ProjectPaths { get; }
            = projectPaths;

        public Dictionary<string, FileStamp> Sources { get; }
            = sources;

        public IReadOnlyList<string> WalkRoots { get; }
            = walkRoots;

        public HashSet<string> WalkedFiles { get; }
            = walkedFiles;

        public WorkspaceModel? WorkspaceModel { get; set; }
            = workspaceModel;
    }

    // What a use finds changed since the state was made: a reason to load again, or the
    // sources to parse again, or nothing.
    private sealed class Staleness
    {
        private Staleness(
            IReadOnlyList<string> changedSources,
            string? reloadReason)
        {
            ChangedSources
                = changedSources;

            ReloadReason
                = reloadReason;
        }

        public IReadOnlyList<string> ChangedSources { get; }

        public bool IsFresh
            => ReloadReason is null
                && ChangedSources.Count == 0;

        public string? ReloadReason { get; }

        public static Staleness Of(
            SolutionScope solutionScope,
            SessionState state)
        {
            if (!state
                .ProjectPaths
                .SequenceEqual(
                    Sorted(
                        solutionScope
                            .ProjectPaths),
                    StringComparer.Ordinal))
            {
                return Reload(
                    "the project set changed");
            }

            if (!SameEnvironment(
                state
                    .Environment,
                CurrentEnvironment()))
            {
                return Reload(
                    "the environment changed");
            }

            foreach (var (path, stamp) in state
                .ProjectInputs)
            {
                if (FileStamp.Of(path) != stamp)
                {
                    return Reload(
                        $"{path} changed");
                }
            }

            var walked
                = Walk(
                    state
                        .WalkRoots);

            if (walked.Count != state.WalkedFiles.Count
                || !walked
                    .Keys
                    .All(
                        state
                            .WalkedFiles
                            .Contains))
            {
                return Reload(
                    "a file was added or removed");
            }

            List<string> changedSources
                = new();

            foreach (var (path, stamp) in state
                .Sources)
            {
                var current
                    = walked
                        .TryGetValue(
                            path,
                            out var walkedStamp)
                        ? walkedStamp
                        : FileStamp
                            .Of(
                                path);

                if (current is null)
                {
                    return Reload(
                        $"{path} was removed");
                }

                if (current != stamp)
                {
                    changedSources
                        .Add(
                            path);
                }
            }

            if (changedSources.Count > RefreshLimit
                && changedSources.Count * 2
                    > state
                        .Sources
                        .Count)
            {
                return Reload(
                    $"{changedSources.Count} of {state.Sources.Count} source files changed");
            }

            return new Staleness(
                changedSources,
                null);
        }

        public static Staleness Reload(
            string reason)
            => new(
                [],
                reason);
    }
}

/// <summary>How a use of a <see cref="WorkspaceSession"/> got its workspace.</summary>
public enum WorkspaceUse
{
    /// <summary>The workspace was loaded, for the first time or because an input changed.</summary>
    Loaded,
    /// <summary>Changed source files were parsed again into the loaded workspace.</summary>
    Refreshed,
    /// <summary>Nothing changed; the loaded workspace as it was.</summary>
    Reused,
}

/// <summary>
/// What <see cref="WorkspaceSession.Use"/> hands a run: the <see cref="LoadResult"/> as the
/// loader would have made it, how it was got (<see cref="Use"/>, the <see cref="Reason"/> of
/// a load, the <see cref="RefreshedFileCount"/> of a refresh), the session's snapshot, and the
/// session's <see cref="Analyses"/>, where the pre-pass keeps what it can reuse over the
/// model's instances and the run keeps the files it found clean.
/// </summary>
public sealed record WarmWorkspace(
    WorkspaceAnalysisCache Analyses,
    LoadResult LoadResult,
    string? Reason,
    int RefreshedFileCount,
    WorkspaceSnapshot Snapshot,
    WorkspaceUse Use);
