using System.Collections.Concurrent;

namespace Csf.Daemon;

/// <summary>
/// Holds <see cref="WorkspaceSession"/> instances keyed by absolute workspace root.
/// Lazy-loads sessions on first <see cref="GetOrAdd"/>; M1 has no eviction so the
/// dictionary grows monotonically (#207 M1; LRU is M2).
/// </summary>
public sealed class WorkspaceSessionPool
    : IDisposable
{
    // Lazy<T> with ExecutionAndPublication guards against the ConcurrentDictionary
    // GetOrAdd race: the dictionary's factory delegate may run twice in a tight
    // concurrent window, but only one Lazy<>.Value materialisation actually
    // constructs the WorkspaceSession (and its FileSystemWatcher). Without this,
    // racing GetOrAdd calls could leak watchers.
    private readonly ConcurrentDictionary<string, Lazy<WorkspaceSession>> _sessions
        = new(
            StringComparer.Ordinal);

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed
            = true;

        foreach (var entry in _sessions.Values)
        {
            if (entry.IsValueCreated)
            {
                entry
                    .Value
                    .Dispose();
            }
        }

        _sessions
            .Clear();
    }

    public WorkspaceSession GetOrAdd(
        string workspaceRoot)
    {
        ObjectDisposedException.ThrowIf(
            _disposed,
            this);

        var absoluteRoot
            = Path.GetFullPath(
                workspaceRoot);

        return _sessions
            .GetOrAdd(
                absoluteRoot,
                root => new Lazy<WorkspaceSession>(
                    () => new WorkspaceSession(
                        root),
                    LazyThreadSafetyMode
                        .ExecutionAndPublication))
            .Value;
    }

    public void InvalidateAll()
    {
        foreach (var entry in _sessions.Values)
        {
            if (entry.IsValueCreated)
            {
                entry
                    .Value
                    .Invalidate();
            }
        }
    }

    public PoolSnapshot Snapshot()
    {
        var sessionCount
            = 0;

        var totalTrackedFiles
            = 0;

        string? oldestLoadedAt
            = null;

        foreach (var entry in _sessions.Values)
        {
            if (!entry
                .IsValueCreated)
            {
                continue;
            }

            sessionCount++;

            var session
                = entry
                    .Value;

            totalTrackedFiles += session
                .TrackedFileCount;

            var loadedAt
                = session
                    .LoadedAt;

            if (loadedAt is null)
            {
                continue;
            }

            if (oldestLoadedAt is null
                || string.CompareOrdinal(loadedAt, oldestLoadedAt) < 0)
            {
                oldestLoadedAt
                    = loadedAt;
            }
        }

        return new PoolSnapshot(
            oldestLoadedAt,
            sessionCount,
            totalTrackedFiles);
    }
}

/// <summary>
/// Aggregate snapshot of the pool, returned by <see cref="WorkspaceSessionPool.Snapshot"/>
/// for the <c>op:ping</c> response. <see cref="OldestLoadedAt"/> uses ISO-8601 ordinal
/// comparison (string ordering matches chronological for the format the sessions emit).
/// </summary>
public sealed record PoolSnapshot(
    string? OldestLoadedAt,
    int SessionCount,
    int TotalTrackedFiles);
