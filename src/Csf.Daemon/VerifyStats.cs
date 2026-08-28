namespace Csf.Daemon;

/// <summary>
/// Thread-safe counter pair for verify-mode sampling stats. Lives in
/// <c>Csf.Daemon</c> so <see cref="DaemonServer"/> can read it for the
/// <c>op:ping</c> response without a reverse dependency on <c>Csf.Cli</c>.
/// </summary>
public sealed class VerifyStats
{
    private long _mismatches;

    private long _sampled;

    /// <summary>Number of mismatches observed since daemon start.</summary>
    public long Mismatches
        => Interlocked
            .Read(
                ref _mismatches);

    /// <summary>Number of requests sampled (double-formatted) since daemon start.</summary>
    public long Sampled
        => Interlocked
            .Read(
                ref _sampled);

    public void RecordMismatch()
        => Interlocked
            .Increment(
                ref _mismatches);

    public void RecordSample()
        => Interlocked
            .Increment(
                ref _sampled);
}
