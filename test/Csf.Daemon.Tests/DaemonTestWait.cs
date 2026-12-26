namespace Csf.Daemon.Tests;

/// <summary>
/// How long a test waits for something a busy machine only delays: a daemon's socket, an
/// answer, a server's end. Such a wait ends as soon as what it waits for has happened, so the
/// ceiling costs a passing run nothing and only bounds what a run spends before it calls the
/// thing lost. A time that carries a test's meaning (an idle timeout, a wait in which nothing
/// may happen) is the test's own and does not belong here.
/// </summary>
internal static class DaemonTestWait
{
    public static readonly TimeSpan Ceiling
        = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long a test holds a run or a load it means to let go itself: longer than
    /// <see cref="Ceiling"/>, so an answer that waited for the held work comes too late.
    /// </summary>
    public static readonly TimeSpan Hold
        = 2 * Ceiling;
}
