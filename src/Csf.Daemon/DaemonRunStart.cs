using System.Threading.Channels;

namespace Csf.Daemon;

/// <summary>
/// Tells a run's client, once, that the run has begun: from then on its files may be written,
/// and the client must not format them again in its own process. The run says so itself once
/// it stands in its client's folder; its first write and its end say so too, so that no output
/// and no exit code reaches the client before it.
/// </summary>
internal sealed class DaemonRunStart(
    ChannelWriter<DaemonResponse> responses)
{
    private readonly Lock _lock
        = new();

    private bool _signalled;

    /// <summary>
    /// Whether the client has been told: a run that fails before this tells it that nothing
    /// was written.
    /// </summary>
    public bool Signalled
    {
        get
        {
            lock (_lock)
            {
                return _signalled;
            }
        }
    }

    /// <summary>
    /// Queues the <c>started</c> response, the first time only. A write on the other stream
    /// waits here until it is queued, so it cannot overtake it.
    /// </summary>
    public void Signal()
    {
        lock (_lock)
        {
            if (_signalled)
            {
                return;
            }

            _signalled
                = true;

            responses
                .TryWrite(
                    new DaemonResponse(
                        Deferred: null,
                        EndOfLine: null,
                        Error: null,
                        Evictions: null,
                        Files: null,
                        Identity: null,
                        InsertFinalNewline: null,
                        LoadedAt: null,
                        MaxSessions: null,
                        Sessions: null,
                        Status: DaemonStatus.Started,
                        Text: null,
                        Utf8Bom: null,
                        VerifyMismatches: null,
                        VerifySampled: null,
                        Workspace: null));
        }
    }
}
