namespace Csf.Daemon.Transport;

/// <summary>
/// One holder at a time of a lock file that stands beside an endpoint. Two locks go with
/// each endpoint: the <em>spawn</em> lock, which the clients take so that one of them starts
/// the server while the others wait for it to answer, and the <em>bind</em> lock, which a
/// server takes around its probe-unlink-bind so that two servers starting at once cannot
/// each unlink the other's socket. <see cref="FileShare.None"/> makes the operating system
/// keep the lock (flock on Unix, a sharing mode on Windows) and let it go when the holder
/// exits, however it exits, so a lock never outlives its process. The lock file itself is
/// never deleted: a lock lives on the open file, and deleting the file would let the next
/// opener take a lock of its own on a new one.
/// </summary>
public sealed class EndpointLock
    : IDisposable
{
    private static readonly TimeSpan PollInterval
        = TimeSpan
            .FromMilliseconds(
                10);

    private readonly FileStream _file;

    private EndpointLock(
        FileStream file)
        => _file = file;

    /// <summary>
    /// Takes the lock at <paramref name="lockPath"/>, waiting up to <paramref name="timeout"/>
    /// for its holder to let it go.
    /// </summary>
    /// <exception cref="TimeoutException">The lock was held for the whole of <paramref name="timeout"/>.</exception>
    public static EndpointLock Acquire(
        string lockPath,
        TimeSpan timeout)
    {
        var deadline
            = DateTime.UtcNow + timeout;

        while (true)
        {
            if (TryAcquire(
                    lockPath) is { } endpointLock)
            {
                return endpointLock;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"the lock '{lockPath}' was held by another process for {timeout.TotalMilliseconds:F0}ms");
            }

            Thread
                .Sleep(
                    PollInterval);
        }
    }

    /// <summary>The bind lock's path for <paramref name="endpoint"/>.</summary>
    public static string BindLockPath(
        string endpoint)
        => LockPath(
            endpoint,
            "bind");

    /// <inheritdoc/>
    public void Dispose()
        => _file
            .Dispose();

    /// <summary>The spawn lock's path for <paramref name="endpoint"/>.</summary>
    public static string SpawnLockPath(
        string endpoint)
        => LockPath(
            endpoint,
            "spawn");

    // A rooted endpoint is a Unix socket path: its locks stand beside it. A pipe name has no
    // folder, so its locks go to the temp folder under the pipe's own name.
    private static string LockPath(
        string endpoint,
        string kind)
        => Path
            .IsPathRooted(
                endpoint)
            ? $"{endpoint}.{kind}.lock"
            : Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-{endpoint}.{kind}.lock");

    /// <summary>
    /// Takes the lock at <paramref name="lockPath"/> if nobody holds it; null when another
    /// process holds it.
    /// </summary>
    public static EndpointLock? TryAcquire(
        string lockPath)
    {
        try
        {
            return new EndpointLock(
                new FileStream(
                    lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.None));
        }
        catch (IOException)
        {
            // Held by another process: the sharing mode refuses a second opener.
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
