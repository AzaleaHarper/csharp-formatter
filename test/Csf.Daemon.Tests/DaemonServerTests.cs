using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Integration tests for <see cref="DaemonServer"/>: start the server in-process,
/// connect a client, send requests, and verify responses.
/// </summary>
public class DaemonServerTests
    : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts
        = new();

    private readonly DaemonServer _server;

    private readonly Task _serverTask;

    private readonly string _socketPath;

    private readonly string _tempDir;

    public DaemonServerTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-daemon-test-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "test.sock");

        _server
            = new DaemonServer(
                _socketPath,
                _tempDir);

        _serverTask
            = _server
                .RunAsync(
                    _cts
                        .Token);
    }

    /// <summary>
    /// Connecting to a non-existent socket path must return an errored response,
    /// never leak a <see cref="System.Net.Sockets.SocketException"/> to the caller.
    /// </summary>
    [Fact]
    public async Task Client_Connect_To_Missing_Socket_Returns_Errored_Response()
    {
        var nonExistentSocketPath
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-no-such-socket-{Guid.NewGuid():N}.sock");

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    nonExistentSocketPath);

        DaemonRequest daemonRequest
            = new(
                Op: DaemonOp.Ping,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse
                    .Status);

        Assert
            .NotNull(
                daemonResponse
                    .Error);

        Assert
            .Contains(
                "daemon connect failed",
                daemonResponse
                    .Error);
    }

    public async ValueTask DisposeAsync()
    {
        GC
            .SuppressFinalize(
                this);

        await _cts
            .CancelAsync();

        try
        {
            await _serverTask
                .WaitAsync(
                    TimeSpan
                        .FromSeconds(
                            5));
        }
        catch (OperationCanceledException)
        {
            // Expected.
        }
        catch (Exception)
        {
            // Best-effort cleanup.
        }

        _cts
            .Dispose();

        if (Directory
            .Exists(
                _tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task Ping_Returns_Configured_Identity()
    {
        var tempDirectory
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-ping-identity-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                tempDirectory);

        try
        {
            var socketPath
                = Path
                    .Combine(
                        tempDirectory,
                        "ping.sock");

            using CancellationTokenSource cts
                = new();

            using DaemonServer daemonServer
                = new(
                    identity: "build-identity-xyz",
                    socketPath: socketPath,
                    workspaceRoot: tempDirectory);

            var task
                = daemonServer
                    .RunAsync(
                        cts
                            .Token);

            using CancellationTokenSource socketWaitCts
                = new(
                    TimeSpan
                        .FromSeconds(
                            10));

            while (!File
                .Exists(
                    socketPath))
            {
                await Task
                    .Delay(
                        10,
                        socketWaitCts
                            .Token);
            }

            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Op: DaemonOp.Ping,
                            Workspace: null));

            Assert
                .Equal(
                    DaemonStatus.Ok,
                    daemonResponse
                        .Status);

            Assert
                .Equal(
                    "build-identity-xyz",
                    daemonResponse
                        .Identity);

            await cts
                .CancelAsync();

            try
            {
                await task
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                5));
            }
            catch (OperationCanceledException)
            {
                // Expected.
            }
        }
        finally
        {
            if (Directory
                .Exists(
                    tempDirectory))
            {
                Directory
                    .Delete(
                        tempDirectory,
                        recursive: true);
            }
        }
    }

    [Fact]
    public async Task Ping_Returns_Ok_With_Workspace()
    {
        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Op: DaemonOp.Ping,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse
                    .Status);

        Assert
            .NotNull(
                daemonResponse
                    .Workspace);

        Assert
            .NotNull(
                daemonResponse
                    .LoadedAt);
    }

    /// <summary>
    /// Sending malformed (non-JSON) bytes to the server must not crash the server
    /// and must result in an errored response returned to the client.
    /// </summary>
    [Fact]
    public async Task Server_Returns_Error_For_Malformed_Json_Request()
    {
        await WaitForSocketAsync();

        // Send raw non-JSON text directly over the socket — bypasses DaemonSerializer.
        using System.Net.Sockets.Socket socket
            = new(
                System
                    .Net
                    .Sockets
                    .AddressFamily
                    .Unix,
                System
                    .Net
                    .Sockets
                    .SocketType
                    .Stream,
                System
                    .Net
                    .Sockets
                    .ProtocolType
                    .Unspecified);

        await socket
            .ConnectAsync(
                new System.Net.Sockets.UnixDomainSocketEndPoint(
                    _socketPath));

        await using System.Net.Sockets.NetworkStream networkStream
            = new(
                socket,
                ownsSocket: false);

        using StreamReader streamReader
            = new(
                networkStream,
                leaveOpen: true);

        await using StreamWriter streamWriter
            = new(
                networkStream,
                leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };

        // Send a non-JSON payload.
        await streamWriter
            .WriteLineAsync(
                "THIS IS NOT JSON {{{");

        var responseLine
            = await streamReader
                .ReadLineAsync();

        var daemonResponse
            = DaemonSerializer
                .DeserializeResponse(
                    responseLine);

        Assert
            .NotNull(
                daemonResponse);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse
                    .Status);

        Assert
            .NotNull(
                daemonResponse
                    .Error);

        // Server must still be running — verify it responds to a subsequent ping.
        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Op: DaemonOp.Ping,
                Workspace: null);

        var pingResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Ok,
                pingResponse
                    .Status);
    }

    /// <summary>
    /// The server writes its pid file beside the endpoint as soon as it holds it, and removes
    /// it when it stops; the transport does not.
    /// </summary>
    [Fact]
    public async Task Server_Writes_Its_Pid_File_Until_It_Stops()
    {
        Assert
            .Equal(
                Environment.ProcessId,
                DaemonPidFile
                    .Read(
                        _socketPath));

        await _cts
            .CancelAsync();

        await _serverTask
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        5));

        Assert
            .Null(
                DaemonPidFile
                    .Read(
                        _socketPath));
    }

    [Fact]
    public async Task Shutdown_Stops_Server()
    {
        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Op: DaemonOp.Shutdown,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse
                    .Status);

        // Server should stop shortly.
        await _serverTask
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        5));

        Assert
            .Equal(
                DaemonStopReason.ShutdownRequested,
                _server
                    .StopReason);
    }

    [Fact]
    public async Task Unknown_Op_Returns_Errored()
    {
        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Op: "unknown-op-xyz",
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse
                    .Status);

        Assert
            .Contains(
                "unknown op",
                daemonResponse
                    .Error
                    ?? "");
    }

    // The server starts its accept loop asynchronously; poll until the socket
    // file appears so tests don't race against server startup.
    private async Task WaitForSocketAsync()
    {
        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        10));

        while (!File
            .Exists(
                _socketPath))
        {
            await Task
                .Delay(
                    10,
                    cancellationTokenSource
                        .Token);
        }
    }
}
