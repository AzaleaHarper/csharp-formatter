using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// The words for a daemon that took the connection and did not answer within the client's
/// response timeout: what happened, and the process to end, from the pid file beside the
/// endpoint. Such a daemon is never replaced by a spawn (a second daemon could not bind its
/// endpoint anyway); the user ends it, and the next run starts a fresh one.
/// </summary>
public static class DaemonUnresponsive
{
    public static string Describe(
        string endpoint,
        string? error)
    {
        var what
            = error
                ?? $"the daemon at '{endpoint}' did not answer";

        return DaemonPidFile
            .Read(
                endpoint) is { } pid
            ? $"{what}; its process id is {pid}: end it, and the next run starts a fresh daemon"
            : $"{what}; end the daemon process, and the next run starts a fresh one";
    }
}
