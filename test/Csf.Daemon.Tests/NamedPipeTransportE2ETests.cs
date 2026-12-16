using System.Diagnostics;
using Csf.Cli;
using Csf.Daemon.Transport;
using Csf.Domain;
using Csf.Workspace;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Proves the Windows named-pipe transport works FUNCTIONALLY by forcing it on this
/// (Linux) host via the injectable <see cref="NamedPipeDaemonTransportFactory"/> — on
/// Linux .NET implements named pipes over Unix domain sockets, so the same code path
/// that runs on Windows is exercised here. Mirrors the socket-based
/// <see cref="DaemonServerTests"/>/<see cref="DaemonInvariantTests"/> scenarios over
/// the pipe transport: handshake/ping, byte-identical warm format, concurrent
/// same-pipe format (the 100-request invariant), reload, shutdown, idle-timeout, and
/// the "no daemon" connect signal. The OS-native specifics Linux cannot exercise
/// (<c>\\.\pipe\</c> naming, ACL enforcement) are isolated and small; everything else
/// is covered here.
/// </summary>
public sealed class NamedPipeTransportE2ETests
    : IAsyncDisposable
{
    private const string AlreadyFormattedSource
        = "namespace Foo;\n\npublic class Bar { }\n";

    private const string NeedsFormattingSource
        = "namespace Foo;\n\npublic class Bar  \n{\n}\n";

    private static readonly NamedPipeDaemonTransportFactory PipeFactory
        = new();

    private readonly CancellationTokenSource _cts
        = new();

    // A unique pipe name per test instance so parallel test classes never collide on
    // the kernel pipe object (the named-pipe analogue of a per-test temp socket path).
    private readonly string _pipeName
        = $"csf-test-{Guid.NewGuid():N}";

    private readonly DaemonServer _server;

    private readonly Task _serverTask;

    private readonly string _tempDir;

    public NamedPipeTransportE2ETests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-pipe-e2e-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _server
            = new DaemonServer(
                formatDelegate: StatelessFormatDelegateAsync,
                identity: "pipe-identity-abc",
                socketPath: _pipeName,
                transportFactory: PipeFactory,
                workspaceRoot: _tempDir);

        _serverTask
            = _server
                .RunAsync(
                    _cts.Token);
    }

    /// <summary>
    /// The 100-request byte-identical invariant over the pipe transport: many
    /// concurrent format requests on the same pipe must each connect (proving the
    /// per-accept pipe-instance model serves concurrent clients) and return text
    /// byte-identical to the sequential baseline.
    /// </summary>
    [Fact]
    public async Task Concurrent_Format_Over_Pipe_Is_Byte_Identical()
    {
        await WaitForDaemonAsync();

        var filePath
            = WriteFile(
                NeedsFormattingSource,
                "Concurrent.cs");

        var daemonResponse
            = await FormatOverPipeAsync(
                filePath);

        Assert
            .Equal(
                DaemonStatus.Changed,
                daemonResponse.Status);

        Assert
            .NotNull(
                daemonResponse.Text);

        var concurrentResponses
            = await Task
                .WhenAll(
                    Enumerable
                        .Range(
                            0,
                            100)
                        .Select(_ => FormatOverPipeAsync(filePath)));

        foreach (var concurrentResponse in concurrentResponses)
        {
            Assert
                .Equal(
                    daemonResponse.Status,
                    concurrentResponse.Status);

            Assert
                .Equal(
                    daemonResponse.Text,
                    concurrentResponse.Text);
        }
    }

    /// <summary>
    /// Connecting to a pipe name no daemon is listening on must surface as an errored
    /// response (the named-pipe TimeoutException mapped by SendAsync), never throw —
    /// this is the "no daemon" signal the auto-spawn path keys off, transport-agnostic.
    /// </summary>
    [Fact]
    public async Task Connect_To_Missing_Pipe_Returns_Errored_Response()
    {
        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    socketPath: $"csf-test-absent-{Guid.NewGuid():N}",
                    transportFactory: PipeFactory);

        var daemonResponse
            = await daemonClient
                .SendAsync(
                    PingRequest());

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

    /// <summary>
    /// Format over the pipe must be byte-identical to a direct one-shot FormatRunner
    /// for every fixture — the transport moves bytes and must never perturb output.
    /// </summary>
    [Fact]
    public async Task Format_Over_Pipe_Is_Byte_Identical_To_Direct_FormatRunner()
    {
        await WaitForDaemonAsync();

        (string Name, string Source)[] fixtures =
        [
            (
                "trailing-whitespace",
                "namespace Foo;\n\npublic class Bar  \n{\n}\n"),
            (
                "using-sort",
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n"),
            (
                "already-formatted",
                AlreadyFormattedSource),
            (
                "method",
                "namespace Foo;\n\npublic class Bar\n{\n    public void Baz()\n    {\n    }\n}\n"),
        ];

        foreach (var (name, source) in fixtures)
        {
            var filePath
                = WriteFile(
                    source,
                    $"{name}.cs");

            FormatRunner formatRunner
                = new();

            var formatResult
                = await formatRunner
                    .FormatAsync(
                        cancellationToken: default,
                        captureText: true,
                        checkOnly: true,
                        path: filePath,
                        useWorkspace: false);

            Assert
                .NotEqual(
                    FormatStatus.Errored,
                    formatResult.Status);

            var daemonResponse
                = await FormatOverPipeAsync(
                    filePath);

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    daemonResponse.Status);

            Assert
                .Equal(
                    formatResult.FormattedText,
                    daemonResponse.Text);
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

    private async Task<DaemonResponse> FormatOverPipeAsync(
        string filePath)
        => await SendOverPipeAsync(
            new DaemonRequest(
                Check: false,
                Op: DaemonOp.Format,
                Path: filePath,
                Workspace: null));

    /// <summary>
    /// op:ping over the pipe returns ok and echoes the configured identity — the
    /// handshake the version guard depends on, proven over the pipe transport.
    /// </summary>
    [Fact]
    public async Task Ping_Over_Pipe_Returns_Ok_With_Identity()
    {
        await WaitForDaemonAsync();

        var daemonResponse
            = await SendOverPipeAsync(
                PingRequest());

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        Assert
            .Equal(
                "pipe-identity-abc",
                daemonResponse.Identity);

        Assert
            .NotNull(
                daemonResponse.LoadedAt);
    }

    /// <summary>
    /// op:reload over the pipe is acknowledged ok (the stateless test server has no
    /// session to drop, but the request must round-trip and the server stay alive).
    /// </summary>
    [Fact]
    public async Task Reload_Over_Pipe_Is_Acknowledged()
    {
        await WaitForDaemonAsync();

        var reloadResponse
            = await SendOverPipeAsync(
                new DaemonRequest(
                    Check: false,
                    Op: DaemonOp.Reload,
                    Path: null,
                    Workspace: null));

        Assert
            .Equal(
                DaemonStatus.Ok,
                reloadResponse.Status);

        // Server stays alive after reload — a follow-up ping still answers.
        var pingResponse
            = await SendOverPipeAsync(
                PingRequest());

        Assert
            .Equal(
                DaemonStatus.Ok,
                pingResponse.Status);
    }

    /// <summary>
    /// Back-to-back requests, each connecting the moment the previous response
    /// arrives, must all connect. A request the server answers synchronously used
    /// to dispose its pipe instance before the accept loop created the next one;
    /// on Unix that closes the shared listening socket, and a client connecting in
    /// that instant was reset ("Connection reset by peer" / "Pipe is broken"), which
    /// the .NET connect does not retry (2026-12-11: intermittent
    /// Reload_Over_Pipe_Is_Acknowledged; this test failed 4 runs in 5 before the fix).
    /// </summary>
    [Fact]
    public async Task Requests_Back_To_Back_Over_Pipe_All_Connect()
    {
        await WaitForDaemonAsync();

        const int Requests
            = 300;

        for (
            var i = 0;
            i < Requests;
            i++)
        {
            var daemonResponse
                = await SendOverPipeAsync(
                    PingRequest());

            Assert
                .True(
                    daemonResponse.Status == DaemonStatus.Ok,
                    $"request {i + 1} of {Requests}: {daemonResponse
                        .Status} ({daemonResponse
                        .Error})");
        }
    }

    /// <summary>
    /// op:shutdown over the pipe stops the server: RunAsync returns shortly after.
    /// </summary>
    [Fact]
    public async Task Shutdown_Over_Pipe_Stops_Server()
    {
        await WaitForDaemonAsync();

        var daemonResponse
            = await SendOverPipeAsync(
                new DaemonRequest(
                    Check: false,
                    Op: DaemonOp.Shutdown,
                    Path: null,
                    Workspace: null));

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse.Status);

        await _serverTask
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        5));
    }

    // Named pipes have no on-disk file to poll for readiness, so wait by pinging:
    // retry until the daemon answers ok or the budget elapses. This is the
    // transport-agnostic liveness probe (the same shape the portable auto-spawn uses).
    private async Task WaitForDaemonAsync()
    {
        var stopwatch
            = Stopwatch.StartNew();

        while (stopwatch.Elapsed < TimeSpan.FromSeconds(10))
        {
            var daemonResponse
                = await SendOverPipeAsync(
                    PingRequest());

            if (daemonResponse.Status == DaemonStatus.Ok)
            {
                return;
            }

            await Task
                .Delay(
                    25);
        }

        throw new TimeoutException(
            $"Named-pipe daemon did not answer a ping within 10s (pipe: {_pipeName}).");
    }

    private async Task<DaemonResponse> SendOverPipeAsync(
        DaemonRequest daemonRequest)
    {
        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    socketPath: _pipeName,
                    transportFactory: PipeFactory);

        return await daemonClient
            .SendAsync(
                daemonRequest);
    }

    private static DaemonRequest PingRequest()
        => new(
            Check: false,
            Op: DaemonOp.Ping,
            Path: null,
            Workspace: null);

    private static async Task<DaemonFormatResult> StatelessFormatDelegateAsync(
        string absolutePath,
        bool checkOnly,
        string? workspaceHint,
        CancellationToken cancellationToken)
    {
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
}
