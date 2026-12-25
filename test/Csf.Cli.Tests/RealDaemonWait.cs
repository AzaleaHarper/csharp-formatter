namespace Csf.Cli.Tests;

/// <summary>
/// How long a test waits for csf running as a process of its own: for a daemon until it
/// answers, until its socket is there, until it is gone after a stop; for a run until it has
/// reached a daemon, or has ended. Such a wait ends as soon as what is waited for has
/// happened, so a high ceiling costs a passing run nothing; it only bounds what a run spends
/// before it calls the process lost. csf itself gives a daemon ten
/// seconds and then formats in process; a test that is about the daemon has nothing to fall
/// back on, and a test runner that shares its processors with other work starts a daemon many
/// times slower, with nothing in the daemon changed.
/// </summary>
internal static class RealDaemonWait
{
    internal static readonly TimeSpan Ceiling
        = TimeSpan.FromMinutes(2);
}
