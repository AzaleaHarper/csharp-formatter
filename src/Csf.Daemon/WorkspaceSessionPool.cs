namespace Csf.Daemon;

/// <summary>
/// Holds <see cref="WorkspaceSession"/> instances by key: the solution a run's files belong
/// to (<see cref="WorkspaceSessionKey"/>), or an absolute folder for the folder-shaped admin
/// path. Keys are taken as given. Acquire returns a <see cref="WorkspaceSessionLease"/>; the
/// underlying session lives until all leases release. Acquire also maintains a head-to-tail
/// LRU ordering (head = most-recently-acquired) that eviction walks from the tail.
/// <para>
/// Lock ordering invariant: pool <c>_lock</c> is acquired before any session
/// <see cref="WorkspaceSession"/>'s internal lock. Session code never calls
/// back into Pool while holding its lock — the only callback path (lease
/// disposal → <see cref="Release"/>) runs from user code outside any session
/// lock. Verified by inspection; spec §3.6.
/// </para>
/// </summary>
public sealed class WorkspaceSessionPool
    : IDisposable
{
    /// <summary>The longest the pool waits between two sweeps for idle sessions.</summary>
    public static readonly TimeSpan MaxIdleSweepPeriod
        = TimeSpan
            .FromMinutes(
                1);

    /// <summary>The shortest the pool waits between two sweeps for idle sessions.</summary>
    public static readonly TimeSpan MinIdleSweepPeriod
        = TimeSpan
            .FromSeconds(
                1);

    private long _evictions;

    // Sweeps idle sessions on its own: a sweep that ran only on the next Acquire kept the
    // last sessions of a quiet daemon, and their memory, for as long as nobody asked for
    // another. Null when sessions never idle out.
    private readonly ITimer? _idleSweepTimer;

    private bool _isDisposed;

    private readonly object _lock
        = new();

    private readonly LinkedList<string> _lruOrder
        = new();

    private readonly int _maxSessions;

    private readonly Action<EvictionEvent>? _onEvict;

    private readonly TimeSpan _sessionIdle;

    private readonly Dictionary<string, Entry> _sessions
        = new(
            StringComparer.Ordinal);

    // The clock behind every idle decision: a test drives it by hand (a real-time test
    // flaked on a busy CI machine, 2026-12-12).
    private readonly TimeProvider _timeProvider;

    public WorkspaceSessionPool(
        int maxSessions = 16,
        Action<EvictionEvent>? onEvict = null,
        TimeSpan? sessionIdle = null,
        TimeProvider? timeProvider = null)
    {
        _maxSessions
            = maxSessions;

        _onEvict
            = onEvict;

        _sessionIdle
            = sessionIdle
                ?? TimeSpan.Zero;

        _timeProvider
            = timeProvider
                ?? TimeProvider.System;

        if (_sessionIdle > TimeSpan.Zero)
        {
            var period
                = IdleSweepPeriod(
                    _sessionIdle);

            _idleSweepTimer
                = _timeProvider
                    .CreateTimer(
                        _ => SweepIdleNow(),
                        null,
                        period,
                        period);
        }
    }

    /// <summary>
    /// The session for <paramref name="key"/>, made when the pool has none: for a solution key,
    /// one that loads for <paramref name="seedScope"/> when used with no files of its own; for
    /// a folder, one over the folder.
    /// </summary>
    public WorkspaceSessionLease Acquire(
        string key,
        IReadOnlyList<string>? seedScope = null)
    {
        var absoluteRoot
            = key;

        List<EvictionEvent> pendingEvents;

        WorkspaceSessionLease workspaceSessionLease;

        lock (_lock)
        {
            ObjectDisposedException
                .ThrowIf(
                    _isDisposed,
                    this);

            if (_sessions.TryGetValue(absoluteRoot, out var existingEntry))
            {
                // Touch: move LRU node to head
                _lruOrder
                    .Remove(
                        existingEntry.LruNode);

                _lruOrder
                    .AddFirst(
                        existingEntry.LruNode);

                if (existingEntry.MarkedForEviction)
                {
                    existingEntry
                        .MarkedForEviction
                        = false;

                    existingEntry
                        .MarkedForEvictionReason
                        = null;
                }

                existingEntry
                    .LastAcquiredAt
                    = _timeProvider
                        .GetUtcNow();

                existingEntry
                    .LeaseCount++;

                return new WorkspaceSessionLease(
                    existingEntry,
                    this);
            }

            pendingEvents
                = SweepIdleSessions();

            var capEvents
                = EvictWhileOverCap();

            if (capEvents is not null)
            {
                pendingEvents
                    .AddRange(
                        capEvents);
            }

            var lruNode
                = _lruOrder
                    .AddFirst(
                        absoluteRoot);

            Entry entry
                = new()
                {
                    LruNode = lruNode,
                    Session
                        = seedScope is null
                            ? new WorkspaceSession(
                                absoluteRoot)
                            : new WorkspaceSession(
                                absoluteRoot,
                                seedScope),
                };

            entry
                .LastAcquiredAt
                = _timeProvider
                    .GetUtcNow();

            entry
                .LeaseCount++;

            _sessions[absoluteRoot]
                = entry;

            workspaceSessionLease
                = new WorkspaceSessionLease(
                    entry,
                    this);
        }

        DispatchEvictionEvents(
            pendingEvents);

        return workspaceSessionLease;
    }

    private List<EvictionEvent>? EvictWhileOverCap()
    {
        if (_maxSessions == 0)
        {
            return null;
        }

        List<EvictionEvent>? pendingEvents
            = null;

        while (_sessions.Count >= _maxSessions)
        {
            var tailNode
                = _lruOrder
                    .Last;

            if (tailNode is null)
            {
                return pendingEvents;
            }

            var entry
                = _sessions[tailNode.Value];

            if (entry.LeaseCount == 0)
            {
                _sessions
                    .Remove(
                        tailNode.Value);

                _lruOrder
                    .Remove(
                        tailNode);

                var loadedAt
                    = entry
                        .Session
                        .LastLoadedAtOrNull
                        ?.ToString(
                            "o")
                        ?? string.Empty;

                entry
                    .Session
                    .Dispose();

                _evictions++;

                pendingEvents
                    ??= [];

                pendingEvents
                    .Add(
                        new EvictionEvent(
                            LoadedAt: loadedAt,
                            Reason: "lru",
                            WorkspaceRoot: tailNode.Value));

                continue;
            }

            if (!entry
                .MarkedForEviction)
            {
                entry
                    .MarkedForEviction
                    = true;

                entry
                    .MarkedForEvictionReason
                    = "lru";

                // Rotate the pinned-marked node to the head so the next iteration
                // sees the next-oldest tail. The deferred-Dispose in Release will
                // remove this node entirely once the lease releases.
                _lruOrder
                    .Remove(
                        tailNode);

                _lruOrder
                    .AddFirst(
                        tailNode);

                continue;
            }

            // All tail candidates are pinned + already marked — accept over-cap
            return pendingEvents;
        }

        return pendingEvents;
    }

    /// <summary>
    /// Adds <paramref name="workspaceRoot"/> to the pool and eagerly loads it.
    /// Idempotent: re-adding an already-loaded workspace returns the existing
    /// snapshot without reloading. Returns the captured
    /// <see cref="WorkspaceSnapshot"/> for the loaded session. Throws
    /// <see cref="ObjectDisposedException"/> if the pool is disposed. Propagates
    /// exceptions from <see cref="WorkspaceSession.Snapshot"/>'s LoadSession path
    /// — the caller (typically <see cref="DaemonServer"/>'s add-workspace handler)
    /// catches and turns them into an <c>errored</c> response.
    /// </summary>
    public WorkspaceSnapshot AddEagerly(
        string workspaceRoot)
    {
        try
        {
            using var workspaceSessionLease
                = Acquire(
                    workspaceRoot);

            return workspaceSessionLease
                .Session
                .Snapshot();
        }
        catch
        {
            // A workspace that does not load is not added: the pool would list a session
            // that cannot serve, for a folder that may not exist.
            Remove(
                workspaceRoot);

            throw;
        }
    }

    /// <summary>Whether the pool holds a session for <paramref name="key"/>.</summary>
    public bool Contains(
        string key)
    {
        lock (_lock)
        {
            return _sessions
                .ContainsKey(
                    key);
        }
    }

    public void Dispose()
    {
        // Outside the lock: a sweep running on the timer's thread takes the lock itself.
        _idleSweepTimer
            ?.Dispose();

        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed
                = true;

            foreach (var entry in _sessions
                    .Values)
            {
                entry
                    .Session
                    .Dispose();
            }

            _sessions
                .Clear();

            _lruOrder
                .Clear();
        }
    }

    internal WorkspaceSession? GetSessionForTesting(
        string workspaceRoot)
    {
        lock (_lock)
        {
            return _sessions
                .TryGetValue(
                    workspaceRoot,
                    out var entry)
                ? entry
                    .Session
                : null;
        }
    }

    /// <summary>
    /// How often the pool looks for idle sessions when they idle out after
    /// <paramref name="sessionIdle"/>: a tenth of that, between <see cref="MinIdleSweepPeriod"/>
    /// and <see cref="MaxIdleSweepPeriod"/>, so a session outlives its idle time by a minute
    /// at most with the default hour.
    /// </summary>
    public static TimeSpan IdleSweepPeriod(
        TimeSpan sessionIdle)
    {
        var tenth
            = sessionIdle / 10;

        if (tenth < MinIdleSweepPeriod)
        {
            return MinIdleSweepPeriod;
        }

        return tenth > MaxIdleSweepPeriod
            ? MaxIdleSweepPeriod
            : tenth;
    }

    internal IReadOnlyList<string> Internal_LruOrderForTesting()
    {
        lock (_lock)
        {
            return _lruOrder
                .ToList();
        }
    }

    public void Invalidate(
        string workspaceRoot)
    {
        var absoluteRoot
            = workspaceRoot;

        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            if (_sessions.TryGetValue(absoluteRoot, out var entry))
            {
                entry
                    .Session
                    .Invalidate();
            }
        }
    }

    public void InvalidateAll()
    {
        lock (_lock)
        {
            foreach (var entry in _sessions
                    .Values)
            {
                entry
                    .Session
                    .Invalidate();
            }
        }
    }

    internal void Release(
        Entry entry)
    {
        EvictionEvent? evictionEvent
            = null;

        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            entry
                .LeaseCount--;

            if (entry.LeaseCount > 0
                || !entry
                    .MarkedForEviction)
            {
                return;
            }

            _sessions
                .Remove(
                    entry
                        .LruNode
                        .Value);

            _lruOrder
                .Remove(
                    entry.LruNode);

            var loadedAt
                = entry
                    .Session
                    .LastLoadedAtOrNull
                    ?.ToString(
                        "o")
                    ?? string.Empty;

            entry
                .Session
                .Dispose();

            _evictions++;

            evictionEvent
                = new EvictionEvent(
                    LoadedAt: loadedAt,
                    Reason: entry.MarkedForEvictionReason ?? "lru",
                    WorkspaceRoot: entry
                        .LruNode
                        .Value);
        }

        if (evictionEvent is null)
        {
            return;
        }

        DispatchEvictionEvents(
            [
                evictionEvent
            ]);
    }

    /// <summary>
    /// Removes <paramref name="workspaceRoot"/> from the pool. Idempotent: returns
    /// <see cref="RemoveOutcome.Affected"/> = false when the workspace is absent.
    /// When the session has no active leases, removal is immediate and synchronous
    /// (returns <see cref="RemoveOutcome.Deferred"/> = false). When active leases
    /// exist, the entry is marked for eviction and disposed by the lease-release path
    /// (returns <see cref="RemoveOutcome.Deferred"/> = true). Emits an
    /// <see cref="EvictionEvent"/> with <see cref="EvictionEvent.Reason"/> =
    /// <c>"manual"</c> when the session is actually disposed.
    /// </summary>
    public RemoveOutcome Remove(
        string workspaceRoot)
    {
        var absoluteRoot
            = workspaceRoot;

        EvictionEvent? evictionEvent
            = null;

        RemoveOutcome removeOutcome;

        lock (_lock)
        {
            if (_isDisposed)
            {
                return new RemoveOutcome(
                    Affected: false,
                    Deferred: false,
                    SessionInfo: null);
            }

            if (!_sessions
                .TryGetValue(
                    absoluteRoot,
                    out var entry))
            {
                return new RemoveOutcome(
                    Affected: false,
                    Deferred: false,
                    SessionInfo: null);
            }

            if (entry.LeaseCount == 0)
            {
                var workspaceSessionInfo
                    = SnapshotSessionInfoLocked(
                        entry,
                        workspaceRoot: absoluteRoot);

                _sessions
                    .Remove(
                        absoluteRoot);

                _lruOrder
                    .Remove(
                        entry.LruNode);

                var loadedAt
                    = entry
                        .Session
                        .LastLoadedAtOrNull
                        ?.ToString(
                            "o")
                        ?? string.Empty;

                entry
                    .Session
                    .Dispose();

                _evictions++;

                evictionEvent
                    = new EvictionEvent(
                        LoadedAt: loadedAt,
                        Reason: "manual",
                        WorkspaceRoot: absoluteRoot);

                removeOutcome
                    = new RemoveOutcome(
                        Affected: true,
                        Deferred: false,
                        SessionInfo: workspaceSessionInfo);
            }
            else
            {
                if (!entry
                    .MarkedForEviction)
                {
                    entry
                        .MarkedForEviction
                        = true;

                    // Match the existing pinned-marked LRU rotation pattern from
                    // EvictWhileOverCap: move the marked node to the head so the
                    // tail-walking eviction sweep doesn't re-examine it.
                    _lruOrder
                        .Remove(
                            entry.LruNode);

                    _lruOrder
                        .AddFirst(
                            entry.LruNode);
                }

                // User intent (Remove) wins over a prior LRU mark. Always set "manual" so
                // the resulting EvictionEvent reflects who actually drove the eviction.
                entry
                    .MarkedForEvictionReason
                    = "manual";

                var workspaceSessionInfo
                    = SnapshotSessionInfoLocked(
                        entry,
                        workspaceRoot: absoluteRoot);

                removeOutcome
                    = new RemoveOutcome(
                        Affected: true,
                        Deferred: true,
                        SessionInfo: workspaceSessionInfo);
            }
        }

        if (evictionEvent is not null)
        {
            DispatchEvictionEvents(
                [
                    evictionEvent
                ]);
        }

        return removeOutcome;
    }

    private static WorkspaceSessionInfo SnapshotSessionInfoLocked(
        Entry entry,
        string workspaceRoot)
    {
        var workspaceSnapshot
            = entry
                .Session
                .LastSnapshotOrNull;

        return new WorkspaceSessionInfo(
            LastAcquiredAt: entry
                .LastAcquiredAt
                .ToString(
                    "o"),
            LeaseCount: entry.LeaseCount,
            LoadedAt: workspaceSnapshot
                ?.LoadedAt
                .ToString(
                    "o"),
            MarkedForEviction: entry.MarkedForEviction,
            TrackedFileCount: workspaceSnapshot?.TrackedFileCount ?? 0,
            WorkspaceRoot: workspaceRoot);
    }

    public PoolSnapshot Snapshot()
    {
        lock (_lock)
        {
            var sessionCount
                = 0;

            var totalTrackedFiles
                = 0;

            DateTimeOffset? oldestLoadedAt
                = null;

            foreach (var entry in _sessions
                    .Values)
            {
                sessionCount++;

                var workspaceSnapshot
                    = entry
                        .Session
                        .LastSnapshotOrNull;

                if (workspaceSnapshot is null)
                {
                    continue;
                }

                totalTrackedFiles
                    += workspaceSnapshot
                        .TrackedFileCount;

                if (oldestLoadedAt is null
                    || workspaceSnapshot.LoadedAt < oldestLoadedAt.Value)
                {
                    oldestLoadedAt
                        = workspaceSnapshot
                            .LoadedAt;
                }
            }

            return new PoolSnapshot(
                Evictions: _evictions,
                MaxSessions: _maxSessions,
                OldestLoadedAt: oldestLoadedAt
                    ?.ToString(
                        "o"),
                SessionCount: sessionCount,
                TotalTrackedFiles: totalTrackedFiles);
        }
    }

    public IReadOnlyList<WorkspaceSessionSnapshot> SnapshotSessions()
    {
        lock (_lock)
        {
            List<WorkspaceSessionSnapshot> snapshots
                = new(
                    _lruOrder.Count);

            foreach (var workspaceRoot in _lruOrder)
            {
                var entry
                    = _sessions[workspaceRoot];

                // Use LastSnapshotOrNull (peek) so an op:list-sessions call
                // never forces a LoadSession on an unloaded session — matches
                // the pre-Phase-4 wire semantic where unloaded sessions
                // emitted null LoadedAt and zero TrackedFileCount.
                var workspaceSnapshot
                    = entry
                        .Session
                        .LastSnapshotOrNull;

                snapshots
                    .Add(
                        new WorkspaceSessionSnapshot(
                            LastAcquiredAt: entry.LastAcquiredAt,
                            LeaseCount: entry.LeaseCount,
                            LoadedAt: workspaceSnapshot
                                ?.LoadedAt
                                .ToString(
                                    "o"),
                            MarkedForEviction: entry.MarkedForEviction,
                            TrackedFileCount: workspaceSnapshot
                                ?.TrackedFileCount
                                ?? 0,
                            WorkspaceRoot: workspaceRoot));
            }

            return snapshots;
        }
    }

    /// <summary>
    /// Evicts the sessions that have been idle for longer than the session idle time, as
    /// the sweep timer does; the eviction callback runs outside the pool's lock.
    /// </summary>
    public void SweepIdleNow()
    {
        List<EvictionEvent> pendingEvents;

        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            pendingEvents
                = SweepIdleSessions();
        }

        DispatchEvictionEvents(
            pendingEvents);
    }

    private List<EvictionEvent> SweepIdleSessions()
    {
        if (_sessionIdle <= TimeSpan.Zero)
        {
            return [];
        }

        var dateTimeOffset
            = _timeProvider.GetUtcNow() - _sessionIdle;

        List<EvictionEvent> pendingEvents
            = new();

        var nodeIterator
            = _lruOrder
                .Last;

        while (nodeIterator is not null)
        {
            var previous
                = nodeIterator
                    .Previous;

            var entry
                = _sessions[nodeIterator.Value];

            if (entry.LeaseCount == 0
                && entry.LastAcquiredAt < dateTimeOffset)
            {
                _sessions
                    .Remove(
                        nodeIterator.Value);

                _lruOrder
                    .Remove(
                        nodeIterator);

                var loadedAt
                    = entry
                        .Session
                        .LastLoadedAtOrNull
                        ?.ToString(
                            "o")
                        ?? string.Empty;

                entry
                    .Session
                    .Dispose();

                _evictions++;

                pendingEvents
                    .Add(
                        new EvictionEvent(
                            LoadedAt: loadedAt,
                            Reason: "idle",
                            WorkspaceRoot: nodeIterator.Value));
            }

            nodeIterator
                = previous;
        }

        return pendingEvents;
    }

    private void DispatchEvictionEvents(
        IReadOnlyList<EvictionEvent>? events)
    {
        if (events is null
            || _onEvict is null)
        {
            return;
        }

        foreach (var evictionEvent in events)
        {
            try
            {
                _onEvict(
                    evictionEvent);
            }
            catch (Exception exception)
            {
                Console
                    .Error
                    .WriteLine(
                        $"csf daemon: onEvict callback failed: {exception
                            .Message}");
            }
        }
    }

    internal sealed class Entry
    {
        public DateTimeOffset LastAcquiredAt;

        public int LeaseCount;

        public bool MarkedForEviction;

        // When MarkedForEviction is set, this records why. "lru" for cap-driven
        // pinned-marking (set by EvictWhileOverCap), "manual" for a Remove call.
        // Null until first marking; once non-null, drives the EvictionEvent emitted
        // by Release when the last lease releases.
        public string? MarkedForEvictionReason;

        public required LinkedListNode<string> LruNode { get; init; }

        public required WorkspaceSession Session { get; init; }
    }
}

/// <summary>
/// Refcounted lease over a <see cref="WorkspaceSession"/>. Acquired via
/// <see cref="WorkspaceSessionPool.Acquire"/>; releases the refcount on
/// <see cref="Dispose"/>. Use with <c>using</c>. Single-Dispose; double-Dispose
/// corrupts the pool invariant.
/// </summary>
public readonly struct WorkspaceSessionLease
    : IDisposable
{
    private readonly WorkspaceSessionPool.Entry _entry;

    private readonly WorkspaceSessionPool _pool;

    internal WorkspaceSessionLease(
        WorkspaceSessionPool.Entry entry,
        WorkspaceSessionPool pool)
    {
        _entry
            = entry;

        _pool
            = pool;
    }

    public WorkspaceSession Session
        => _entry
            .Session;

    public void Dispose()
        => _pool
            .Release(
                _entry);
}

/// <summary>
/// Aggregate snapshot of the pool, returned by <see cref="WorkspaceSessionPool.Snapshot"/>
/// for the <c>op:ping</c> response. <see cref="OldestLoadedAt"/> is computed by
/// <see cref="DateTimeOffset"/> comparison across loaded sessions and emitted as
/// an ISO-8601 string at the wire boundary.
/// <see cref="Evictions"/> is the lifetime count; <see cref="MaxSessions"/> mirrors the
/// pool's cap (0 = unbounded).
/// </summary>
public sealed record PoolSnapshot(
    long Evictions,
    int MaxSessions,
    string? OldestLoadedAt,
    int SessionCount,
    int TotalTrackedFiles);

/// <summary>
/// Notification payload for a single session eviction. Delivered to the pool's
/// <c>onEvict</c> callback AFTER the eviction is committed and the pool lock
/// is released. <see cref="Reason"/> is <c>"lru"</c> for cap-driven eviction,
/// <c>"idle"</c> for per-session idle eviction (#207 M4), or <c>"manual"</c> for
/// explicit <see cref="WorkspaceSessionPool.Remove"/> calls (#202).
/// </summary>
public sealed record EvictionEvent(
    string LoadedAt,
    string Reason,
    string WorkspaceRoot);

/// <summary>
/// Outcome of a <see cref="WorkspaceSessionPool.Remove"/> call. <see cref="Affected"/>
/// is true iff the workspace was present in the pool. <see cref="Deferred"/> is true
/// when active leases prevented immediate disposal — the entry is marked-for-eviction
/// and will be disposed when the last lease releases. <see cref="SessionInfo"/> is the
/// wire-shape info for the affected (or just-marked) session; null when
/// <see cref="Affected"/> is false.
/// </summary>
public sealed record RemoveOutcome(
    bool Affected,
    bool Deferred,
    WorkspaceSessionInfo? SessionInfo);

/// <summary>
/// Point-in-time snapshot of a single live <see cref="WorkspaceSession"/>, returned
/// by <see cref="WorkspaceSessionPool.SnapshotSessions"/>. Order in the returned list
/// is LRU head→tail (most-recently-acquired first).
/// </summary>
public sealed record WorkspaceSessionSnapshot(
    DateTimeOffset LastAcquiredAt,
    int LeaseCount,
    string? LoadedAt,
    bool MarkedForEviction,
    int TrackedFileCount,
    string WorkspaceRoot);
