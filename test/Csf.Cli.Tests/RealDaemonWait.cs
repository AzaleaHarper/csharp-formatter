namespace Csf.Cli.Tests;

/// <summary>
/// How long a test waits for a csf daemon that runs as a process of its own: until it answers,
/// until its socket is there, until it is gone after a stop. Such a wait ends as soon as the
/// daemon has done what is waited for, so a high ceiling costs a passing run nothing; it only
/// bounds what a run spends before it calls the daemon lost. csf itself gives a daemon ten
/// seconds and then formats in process; a test that is about the daemon has nothing to fall
/// back on, and a test runner that shares its processors with other work starts a daemon many
/// times slower, with nothing in the daemon changed.
/// </summary>
internal static class RealDaemonWait
{
    internal static readonly TimeSpan Ceiling
        = TimeSpan.FromMinutes(2);
}
