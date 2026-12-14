namespace Csf.Daemon;

/// <summary>
/// How a run sent to the daemon ended. <see cref="ExitCode"/> is the run's exit code when it
/// <see cref="DaemonRunOutcome.Completed"/>; <see cref="Error"/> says why it did not, when it
/// did not.
/// </summary>
public sealed record DaemonRunResult(
    string? Error,
    int ExitCode,
    DaemonRunOutcome Outcome);

/// <summary>
/// The ways a run sent to the daemon can end.
/// </summary>
public enum DaemonRunOutcome
{
    /// <summary>
    /// The daemon was serving another run, and did nothing of this one.
    /// </summary>
    Busy,
    /// <summary>
    /// The run ended, with its exit code.
    /// </summary>
    Completed,
    /// <summary>
    /// The daemon took the run on and stopped before it ended: some of it may be done.
    /// </summary>
    Interrupted,
    /// <summary>
    /// The daemon could not be reached, or did not take the run on: nothing of it was done.
    /// </summary>
    NotStarted,
}
