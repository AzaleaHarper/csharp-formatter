using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// A client that leaves before its reply, on both transports: the daemon's connection
/// handler ends without an exception, and the daemon serves the next client. The reply write
/// into the departed client was always dropped; on a pipe the writer's closing flush threw
/// the same broken pipe again, out of the handler, where nobody awaited it.
/// </summary>
public sealed class DaemonDepartedClientTests
    : IDisposable
{
    private static readonly TimeSpan Budget
        = TimeSpan.FromSeconds(
            30);

    private readonly string _tempDir
        = Directory.CreateTempSubdirectory(
            "csf-departed-")
            .FullName;

    [Fact]
    public async Task A_Pipe_Client_That_Leaves_Mid_Reply_Faults_Nothing()
        => await AssertHandlerEndsQuietlyAsync(
            new NamedPipeDaemonTransportFactory(),
            $"csf-test-departed-{Guid.NewGuid():N}");

    [Fact]
    public async Task A_Unix_Socket_Client_That_Leaves_Mid_Reply_Faults_Nothing()
        => await AssertHandlerEndsQuietlyAsync(
            new UnixSocketDaemonTransportFactory(),
            Path.Combine(
                _tempDir,
                "departed.sock"));

    // The run handler is held until the client has gone, so the reply is written to a
    // client that has certainly left; a ping's reply could win that race.
    private async Task AssertHandlerEndsQuietlyAsync(
        IDaemonTransportFactory factory,
        string endpoint)
    {
        TaskCompletionSource runEntered
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        TaskCompletionSource clientGone
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        using DaemonServer server
            = new(
                endpoint,
                _tempDir,
                runHandler: async (
                    _,
                    _,
                    _,
                    _,
                    _) =>
                {
                    runEntered
                        .SetResult();

                    await clientGone.Task;

                    return 0;
                },
                transportFactory: factory);

        using CancellationTokenSource stop = new();

        var serving
            = server
                .RunAsync(
                    stop.Token);

        try
        {
            await using (var client
                = await ConnectWhenListeningAsync(
                    endpoint,
                    factory))
            {
                await WriteRequestAsync(
                    client,
                    DaemonRequest.Control(
                        DaemonOp.Run,
                        _tempDir));

                await runEntered
                    .Task
                    .WaitAsync(
                        Budget);
            }

            clientGone
                .SetResult();

            await WaitUntilAsync(
                () => server.ConnectionsEnded == 1);

            Assert.Equal(
                0,
                server.ConnectionsFaulted);

            await using var nextClient
                = await factory
                    .CreateConnector(
                        endpoint)
                    .ConnectAsync(
                        CancellationToken.None);

            await WriteRequestAsync(
                nextClient,
                DaemonRequest.Control(
                    DaemonOp.Ping));

            var pong
                = await ReadResponseAsync(
                    nextClient);

            Assert.Equal(
                DaemonStatus.Ok,
                pong?.Status);
        }
        finally
        {
            await stop
                .CancelAsync();

            await serving
                .WaitAsync(
                    Budget);
        }
    }

    // The listener starts inside RunAsync; until it does, the socket connect fails and the
    // pipe connect waits out its own timeout.
    private static async Task<Stream> ConnectWhenListeningAsync(
        string endpoint,
        IDaemonTransportFactory factory)
    {
        using CancellationTokenSource budget
            = new(
                Budget);

        while (true)
        {
            try
            {
                return await factory
                    .CreateConnector(
                        endpoint)
                    .ConnectAsync(
                        budget.Token);
            }
            catch (Exception exception)
            when (exception is not OperationCanceledException)
            {
                await Task.Delay(
                    20,
                    budget.Token);
            }
        }
    }

    private static async Task WriteRequestAsync(
        Stream connection,
        DaemonRequest request)
    {
        await using StreamWriter streamWriter
            = new(
                connection,
                leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };

        await streamWriter
            .WriteLineAsync(
                DaemonSerializer.SerializeRequest(
                    request));
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition)
    {
        using CancellationTokenSource budget
            = new(
                Budget);

        while (!condition())
        {
            await Task.Delay(
                10,
                budget.Token);
        }
    }

    private static async Task<DaemonResponse?> ReadResponseAsync(
        Stream connection)
    {
        using StreamReader streamReader
            = new(
                connection,
                leaveOpen: true);

        return DaemonSerializer.DeserializeResponse(
            await streamReader
                .ReadLineAsync()
                .WaitAsync(
                    Budget));
    }

    public void Dispose()
    {
        Directory.Delete(
            _tempDir,
            recursive: true);
    }
}
