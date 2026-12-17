namespace Csf.Daemon;

/// <summary>
/// Holds <see cref="WorkspaceSession"/> instances by key: the solution a run's files belong
/// to (<see cref="WorkspaceSessionKey"/>), or an absolute folder for the admin ops. Keys are
/// taken as given. <see cref="Acquire"/> returns a <see cref="WorkspaceSessionLease"/>; a
/// session lives until its leases are all released, and eviction walks the sessions from
/// the least recently acquired.
/// <para>
/// Lock order: the pool's lock before any session's. A session never calls back into the
/// pool under its own lock; the one callback, a lease's disposal, runs from the caller's
/// code outside it.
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

    // The clock behind every idle decision, so a test can drive it by hand.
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

            if (_sessions
                .TryGetValue(
                    absoluteRoot,
                    out var existingEntry))
            {
                _lruOrder
                    .Remove(
                        existingEntry
                            .LruNode);

                _lruOrder
                    .AddFirst(
                        existingEntry
                            .LruNode);

                if (existingEntry
                    .MarkedForEviction)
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
                        tailNode
                            .Value);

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
                            WorkspaceRoot: tailNode
                                .Value));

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

                // To the head, so the next pass sees the next oldest; Release removes the
                // node when the last lease goes.
                _lruOrder
                    .Remove(
                        tailNode);

                _lruOrder
                    .AddFirst(
                        tailNode);

                continue;
            }

            // Every candidate is leased and marked: the pool stays over its cap for now.
            return pendingEvents;
        }

        return pendingEvents;
    }

    /// <summary>
    /// Adds <paramref name="workspaceRoot"/> and loads it now (a loaded one is not loaded
    /// again), returning its snapshot. A failed load propagates, and the workspace is not
    /// kept.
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
        => IdlePeriods
            .TenthClamped(
                MaxIdleSweepPeriod,
                MinIdleSweepPeriod,
                sessionIdle);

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

            if (_sessions
                .TryGetValue(
                    absoluteRoot,
                    out var entry))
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
                    entry
                        .LruNode);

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
                    Reason: entry
                        .MarkedForEvictionReason
                        ?? "lru",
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
    /// Removes <paramref name="workspaceRoot"/>: at once when nothing leases it, else when
    /// its last lease is released (<see cref="RemoveOutcome.Deferred"/>). The eviction
    /// event, when the session is disposed, carries the reason <c>"manual"</c>.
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
                        entry
                            .LruNode);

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

                    // To the head, as EvictWhileOverCap does, so the sweep does not see it again.
                    _lruOrder
                        .Remove(
                            entry
                                .LruNode);

                    _lruOrder
                        .AddFirst(
                            entry
                                .LruNode);
                }

                // A removal asked for outranks an earlier cap mark.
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
            LeaseCount: entry
                .LeaseCount,
            LoadedAt: workspaceSnapshot
                ?.LoadedAt
                .ToString(
                    "o"),
            MarkedForEviction: entry
                .MarkedForEviction,
            TrackedFileCount: workspaceSnapshot
                ?.TrackedFileCount
                ?? 0,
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
                    _lruOrder
                        .Count);

            foreach (var workspaceRoot in _lruOrder)
            {
                var entry
                    = _sessions[workspaceRoot];

                // A peek: listing must not load a session. An unloaded one lists a null
                // LoadedAt and no files.
                var workspaceSnapshot
                    = entry
                        .Session
                        .LastSnapshotOrNull;

                snapshots
                    .Add(
                        new WorkspaceSessionSnapshot(
                            LastAcquiredAt: entry
                                .LastAcquiredAt,
                            LeaseCount: entry
                                .LeaseCount,
                            LoadedAt: workspaceSnapshot
                                ?.LoadedAt
                                .ToString(
                                    "o"),
                            MarkedForEviction: entry
                                .MarkedForEviction,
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
                        nodeIterator
                            .Value);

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
                            WorkspaceRoot: nodeIterator
                                .Value));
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

        // "lru" or "manual", for the eviction event Release raises; null until marked.
        public string? MarkedForEvictionReason;

        public required LinkedListNode<string> LruNode { get; init; }

        public required WorkspaceSession Session { get; init; }
    }
}

/// <summary>
/// A counted hold on a <see cref="WorkspaceSession"/> from <see cref="WorkspaceSessionPool.Acquire"/>,
/// released by <see cref="Dispose"/>, which must run exactly once: a second release would
/// free a hold somebody else has.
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
/// The pool as a whole, for the <c>op:ping</c> response: <see cref="OldestLoadedAt"/> as
/// ISO-8601, <see cref="Evictions"/> over the pool's lifetime, <see cref="MaxSessions"/>
/// its cap (0 = unbounded).
/// </summary>
public sealed record PoolSnapshot(
    long Evictions,
    int MaxSessions,
    string? OldestLoadedAt,
    int SessionCount,
    int TotalTrackedFiles);

/// <summary>
/// One session's eviction, given to the pool's <c>onEvict</c> callback once it is done and
/// the pool's lock released. <see cref="Reason"/> is <c>"lru"</c> (over the cap),
/// <c>"idle"</c> or <c>"manual"</c> (<see cref="WorkspaceSessionPool.Remove"/>).
/// </summary>
public sealed record EvictionEvent(
    string LoadedAt,
    string Reason,
    string WorkspaceRoot);

/// <summary>
/// What <see cref="WorkspaceSessionPool.Remove"/> did: <see cref="Affected"/> when the
/// workspace was in the pool, <see cref="Deferred"/> when leases keep it until the last is
/// released, <see cref="SessionInfo"/> for the session touched (null when none was).
/// </summary>
public sealed record RemoveOutcome(
    bool Affected,
    bool Deferred,
    WorkspaceSessionInfo? SessionInfo);

/// <summary>
/// One live session as <see cref="WorkspaceSessionPool.SnapshotSessions"/> lists them,
/// most recently acquired first.
/// </summary>
public sealed record WorkspaceSessionSnapshot(
    DateTimeOffset LastAcquiredAt,
    int LeaseCount,
    string? LoadedAt,
    bool MarkedForEviction,
    int TrackedFileCount,
    string WorkspaceRoot);
