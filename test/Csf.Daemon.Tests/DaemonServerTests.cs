using Csf.Cli;
using Csf.Domain;
using Csf.Workspace;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Integration tests for <see cref="DaemonServer"/>: start the server in-process,
/// connect a client, send requests, and verify responses.
/// </summary>
public class DaemonServerTests
    : IAsyncDisposable
{
    // An already-formatted file — daemon should report NoChange.
    // This is csf's canonical output for a simple class (single-line body, no workspace).
    private const string AlreadyFormattedSource
        = "namespace Foo;\n\npublic class Bar { }\n";

    // A file that needs formatting — trailing space forces a change.
    private const string NeedsFormattingSource
        = "namespace Foo;\n\npublic class Bar  \n{\n}\n";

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
                StatelessFormatDelegateAsync,
                _socketPath,
                _tempDir);

        _serverTask
            = _server
                .RunAsync(
                    _cts.Token);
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
                Check: false,
                Op: DaemonOp.Ping,
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Error);

        Assert
            .Contains(
                "daemon connect failed",
                daemonResponse.Error);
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

        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task Format_Already_Formatted_File_Returns_NoChange()
    {
        await WaitForSocketAsync();

        var filePath
            = WriteFile(
                AlreadyFormattedSource,
                "AlreadyFormatted.cs");

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Format,
                Path: filePath,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.NoChange,
                daemonResponse.Status);

        Assert
            .Null(
                daemonResponse.Error);

        Assert
            .NotNull(
                daemonResponse.Text);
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
                    cancellationTokenSource.Token);
        }
    }

    private string WriteFile(
        string content,
        string name)
    {
        var path
            = Path
                .Combine(
                    _tempDir,
                    name);

        File
            .WriteAllText(
                path,
                content);

        return path;
    }

    [Fact]
    public async Task Format_Missing_Path_Returns_Errored()
    {
        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Format,
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Error);
    }

    [Fact]
    public async Task Format_Unformatted_File_Returns_Changed_With_Text()
    {
        await WaitForSocketAsync();

        var filePath
            = WriteFile(
                NeedsFormattingSource,
                "NeedsFormatting.cs");

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Format,
                Path: filePath,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Changed,
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Text);

        // The daemon returns the formatted text but does NOT write to disk.
        Assert
            .Equal(
                NeedsFormattingSource,
                await File
                    .ReadAllTextAsync(
                        filePath));
    }

    [Fact]
    public async Task Ping_Includes_Verify_Counters_When_VerifyInfo_Supplied()
    {
        var tempDirectory
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-ping-verify-{Guid.NewGuid():N}");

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
                    formatDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                new DaemonFormatResult(
                                    EndOfLine: null,
                                    ErrorMessage: null,
                                    FormattedText: "",
                                    InsertFinalNewline: null,
                                    Status: DaemonFormatStatus.NoChange,
                                    Utf8Bom: null)),
                    socketPath: socketPath,
                    verifyInfo: () => (Sampled: 127L, Mismatches: 1L),
                    workspaceRoot: tempDirectory);

            var task
                = daemonServer
                    .RunAsync(
                        cts.Token);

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
                        socketWaitCts.Token);
            }

            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert
                .Equal(
                    DaemonStatus.Ok,
                    daemonResponse.Status);

            Assert
                .Equal(
                    127,
                    daemonResponse.VerifySampled);

            Assert
                .Equal(
                    1,
                    daemonResponse.VerifyMismatches);

            Assert
                .Equal(
                    tempDirectory,
                    daemonResponse.Workspace);

            Assert
                .NotNull(
                    daemonResponse.LoadedAt);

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
            if (Directory.Exists(tempDirectory))
            {
                Directory
                    .Delete(
                        tempDirectory,
                        recursive: true);
            }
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
                    formatDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                new DaemonFormatResult(
                                    EndOfLine: null,
                                    ErrorMessage: null,
                                    FormattedText: "",
                                    InsertFinalNewline: null,
                                    Status: DaemonFormatStatus.NoChange,
                                    Utf8Bom: null)),
                    identity: "build-identity-xyz",
                    socketPath: socketPath,
                    workspaceRoot: tempDirectory);

            var task
                = daemonServer
                    .RunAsync(
                        cts.Token);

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
                        socketWaitCts.Token);
            }

            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var daemonResponse
                = await daemonClient
                    .SendAsync(
                        new DaemonRequest(
                            Check: false,
                            Op: DaemonOp.Ping,
                            Path: null,
                            Workspace: null));

            Assert
                .Equal(
                    DaemonStatus.Ok,
                    daemonResponse.Status);

            Assert
                .Equal(
                    "build-identity-xyz",
                    daemonResponse.Identity);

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
            if (Directory.Exists(tempDirectory))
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
                Check: false,
                Op: DaemonOp.Ping,
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Workspace);

        Assert
            .NotNull(
                daemonResponse.LoadedAt);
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
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Error);

        // Server must still be running — verify it responds to a subsequent ping.
        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        DaemonRequest daemonRequest
            = new(
                Check: false,
                Op: DaemonOp.Ping,
                Path: null,
                Workspace: null);

        var pingResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Ok,
                pingResponse.Status);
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
                Check: false,
                Op: DaemonOp.Shutdown,
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        // Server should stop shortly.
        await _serverTask
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        5));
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
                Check: false,
                Op: "unknown-op-xyz",
                Path: null,
                Workspace: null);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    daemonRequest);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse.Status);

        Assert
            .Contains(
                "unknown op",
                daemonResponse.Error ?? "");
    }

    private static DaemonFormatResult FormatSuccess(
        DaemonFormatStatus daemonFormatStatus,
        string? formattedText,
        WhitespaceOptions whitespace)
        => new(
            EndOfLine: whitespace.LineEnding == LineEnding.Crlf
                ? "crlf"
                : null,
            ErrorMessage: null,
            FormattedText: formattedText,
            InsertFinalNewline: whitespace
                .InsertFinalNewline
                ? null
                : false,
            Status: daemonFormatStatus,
            Utf8Bom: whitespace
                .Utf8Bom
                ? true
                : null);

    /// <summary>
    /// Stateless format delegate: builds a fresh FormatRunner per call.
    /// Used by DaemonServer in test (Phase 1 stateless path).
    /// </summary>
    private static async Task<DaemonFormatResult> StatelessFormatDelegateAsync(
        string absolutePath,
        bool checkOnly,
        string? workspaceHint,
        CancellationToken cancellationToken)
    {
        // workspaceHint ignored — DaemonServerTests stub uses a single workspace root.
        _
            = workspaceHint;

        var csfConfigResolver
            = CsfConfigResolver
                .ForScope(
                    [
                        absolutePath
                    ]);

        var csfOptions
            = csfConfigResolver
                .For(
                    absolutePath);

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: csfOptions.ReorderMembers,
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    cancellationToken: cancellationToken,
                    captureText: true,
                    checkOnly: checkOnly,
                    path: absolutePath,
                    useWorkspace: false);

        return formatResult
            .Status switch
        {
            FormatStatus.Changed => FormatSuccess(
                DaemonFormatStatus.Changed,
                formatResult.FormattedText,
                formatResult.Whitespace ?? csfOptions.Whitespace),
            FormatStatus.NoChange => FormatSuccess(
                DaemonFormatStatus.NoChange,
                formatResult.FormattedText,
                formatResult.Whitespace ?? csfOptions.Whitespace),
            _ => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: formatResult.ErrorMessage,
                FormattedText: null,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.Errored,
                Utf8Bom: null),
        };
    }
}
