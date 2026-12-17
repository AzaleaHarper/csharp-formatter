using System.Net.Sockets;
using System.Text;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The request cap over the Unix socket the daemon listens on here: an <c>op:run</c> request
/// longer than <see cref="DaemonServer.MaxRequestLineLength"/> is answered <c>errored</c>
/// with the documented reason and its connection closed, with the rest of it unread; no run
/// begins, and the daemon goes on serving. <see cref="DaemonRequestLineTests"/> feeds the
/// same request from a scripted stream behind a fake transport; this is the real transport,
/// written to as a stray writer would write, in chunks, until the daemon closes on it.
/// </summary>
public sealed class DaemonRequestCapOverSocketTests
    : IAsyncDisposable
{
    private static readonly byte[] RequestHead
        = Encoding
            .ASCII
            .GetBytes(
                "{\"op\":\"run\",\"workspace\":null,\"files\":[\"");

    private static readonly byte[] RequestTail
        = Encoding
            .ASCII
            .GetBytes(
                "\"]}\n");

    private int _runs;

    private readonly DaemonServer _server;

    private readonly Task _serving;

    private readonly string _socketPath;

    private readonly CancellationTokenSource _stop
        = new();

    private readonly string _tempDir;

    public DaemonRequestCapOverSocketTests()
    {
        _tempDir
            = Directory
                .CreateTempSubdirectory(
                    "csf-cap-")
                .FullName;

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "test.sock");

        _server
            = new DaemonServer(
                _socketPath,
                _tempDir,
                runHandler: (_, _, _, _, _) =>
                    {
                        Interlocked
                            .Increment(
                                ref _runs);

                        return Task
                            .FromResult(
                                0);
                    });

        _serving
            = _server
                .RunAsync(
                    _stop
                        .Token);
    }

    [Fact]
    public async Task A_Run_Request_Over_The_Cap_Is_Refused_Over_The_Socket_And_No_Run_Begins()
    {
        using Socket socket
            = new(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        await socket
            .ConnectAsync(
                new UnixDomainSocketEndPoint(
                    _socketPath));

        await using NetworkStream stream
            = new(
                socket,
                ownsSocket: false);

        using StreamReader reader
            = new(
                stream,
                Encoding.UTF8,
                leaveOpen: true);

        // Read as the request is written: the answer comes before the request is whole.
        var firstLine
            = reader
                .ReadLineAsync();

        // One file name of twice the cap: the daemon gives up at the cap, and whatever is
        // left is more than the sockets' buffers hold.
        var fileNameLength
            = 2L * DaemonServer.MaxRequestLineLength;

        var sent
            = await SendUntilClosedAsync(
                fileNameLength,
                socket);

        var line
            = await firstLine
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            30));

        var response
            = DaemonSerializer
                .DeserializeResponse(
                    line
                        ?? string.Empty);

        Assert
            .NotNull(
                response);

        Assert
            .Equal(
                DaemonStatus.Errored,
                response
                    .Status);

        Assert
            .Contains(
                "request longer than 64 MiB",
                response
                    .Error,
                StringComparison.Ordinal);

        // The connection is closed on the daemon's side, and the request was not read whole.
        Assert
            .True(
                await ClosedByPeerAsync(
                    reader),
                "the daemon kept the connection open");

        Assert
            .True(
                sent
                    < RequestHead
                        .Length
                        + fileNameLength
                        + RequestTail
                            .Length,
                $"the daemon took the whole request: {sent} bytes");

        Assert
            .Equal(
                0,
                Volatile
                    .Read(
                        ref _runs));

        // The daemon is still there for the next client.
        var ping
            = await DaemonClient
                .FromExplicitPath(
                    _socketPath)
                .SendAsync(
                    DaemonRequest
                        .Control(
                            DaemonOp.Ping));

        Assert
            .Equal(
                DaemonStatus.Ok,
                ping
                    .Status);
    }

    // Writes the request head, a file name of fileNameLength bytes in chunks, and the tail,
    // for as long as the daemon's end is open; the bytes written before it closed.
    private static async Task<long> SendUntilClosedAsync(
        long fileNameLength,
        Socket socket)
    {
        var chunk
            = new byte[64 * 1024];

        Array
            .Fill(
                chunk,
                (byte)'a');

        long sent
            = 0;

        try
        {
            sent
                += await socket
                    .SendAsync(
                        RequestHead);

            var remaining
                = fileNameLength;

            while (remaining > 0)
            {
                var length
                    = (int)Math
                        .Min(
                            chunk
                                .Length,
                            remaining);

                sent
                    += await socket
                        .SendAsync(
                            chunk
                                .AsMemory(
                                    0,
                                    length));

                remaining
                    -= length;
            }

            sent
                += await socket
                    .SendAsync(
                        RequestTail);
        }
        catch (SocketException)
        {
            // The daemon closed its end: the rest has nowhere to go.
        }

        return sent;
    }

    // Whether the next read finds the connection closed by the daemon: the end of the stream,
    // or the reset Linux reports on a Unix socket whose peer closed with data of ours unread.
    private static async Task<bool> ClosedByPeerAsync(
        StreamReader reader)
    {
        try
        {
            return await reader
                .ReadLineAsync()
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            30)) is null;
        }
        catch (IOException ioException)
        when (ioException
                .InnerException is SocketException
            {
                SocketErrorCode: SocketError.ConnectionReset
            })
        {
            return true;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop
            .CancelAsync();

        try
        {
            await _serving
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            30));
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        _server
            .Dispose();

        _stop
            .Dispose();

        Directory
            .Delete(
                _tempDir,
                recursive: true);
    }
}
