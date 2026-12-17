namespace Csf.Daemon.Transport;

/// <summary>
/// The liveness probe behind <see cref="IDaemonTransportFactory.IsListeningAsync"/>, the same
/// on every transport: connect, send an <c>op:"ping"</c>, and wait briefly for the answer. An
/// endpoint is listening when something accepted the connection. A daemon that accepted and
/// does not answer still holds the endpoint — it is the unresponsive daemon <c>--stop</c>
/// reports with its pid, and no other daemon could bind in its place — so it reads as
/// listening too; only a connect nobody takes (no daemon; a Unix socket file nobody answers
/// on) reads as not listening. The ping is sent so the daemon sees a well-formed request: a
/// probe that connected and dropped the connection left the daemon answering "malformed
/// request" into a closed stream on every poll.
/// </summary>
public static class DaemonEndpointProbe
{
    /// <summary>
    /// How long the probe waits for the ping's answer once connected. Short, because the
    /// answer does not decide the result: it only lets the exchange end on both sides
    /// before the probe closes the connection.
    /// </summary>
    public static readonly TimeSpan AnswerWait
        = TimeSpan
            .FromSeconds(
                1);

    /// <summary>
    /// Whether something accepts connections through <paramref name="connector"/>.
    /// </summary>
    public static async Task<bool> IsListeningAsync(
        IDaemonConnector connector,
        CancellationToken cancellationToken)
    {
        Stream stream;

        try
        {
            stream
                = await connector
                    .ConnectAsync(
                        cancellationToken);
        }
        catch (OperationCanceledException)
        when (cancellationToken
            .IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }

        await using (stream)
        {
            await ExchangePingAsync(
                stream,
                cancellationToken);
        }

        return true;
    }

    // Sends the ping and reads its answer, giving the daemon AnswerWait to make it. Whatever
    // came back, or did not, the endpoint was held.
    private static async Task ExchangePingAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        using var answerWait
            = CancellationTokenSource
                .CreateLinkedTokenSource(
                    cancellationToken);

        answerWait
            .CancelAfter(
                AnswerWait);

        try
        {
            using StreamReader streamReader
                = new(
                    stream,
                    leaveOpen: true);

            await using StreamWriter streamWriter
                = new(
                    stream,
                    leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n",
                };

            await streamWriter
                .WriteLineAsync(
                    DaemonSerializer
                        .SerializeRequest(
                            DaemonRequest
                                .Control(
                                    DaemonOp.Ping))
                        .AsMemory(),
                    answerWait
                        .Token);

            await streamReader
                .ReadLineAsync(
                    answerWait
                        .Token);
        }
        catch (OperationCanceledException)
        when (cancellationToken
            .IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        when (exception is OperationCanceledException
            or IOException
            or ObjectDisposedException)
        {
            // The daemon did not answer within AnswerWait, or closed the connection first.
        }
    }
}
