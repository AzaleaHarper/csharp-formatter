using Csf.Cli;
using Csf.Workspace;
using Xunit;

namespace Csf.Daemon.Tests;

public class DaemonVerifyEndToEndTests
    : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts
        = new();

    private readonly string _tempDir;

    private readonly string _verifyLogPath;

    private WorkspaceSession? _workspaceSession;

    public DaemonVerifyEndToEndTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-verify-e2e-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _verifyLogPath
            = Path
                .Combine(
                    _tempDir,
                    "csf",
                    "verify-mismatches.log");
    }

    public async ValueTask DisposeAsync()
    {
        GC
            .SuppressFinalize(
                this);

        _workspaceSession
            ?.Dispose();

        await _cts
            .CancelAsync();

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
    public async Task Injected_Staleness_Triggers_Mismatch_Returns_Fresh()
    {
        // Strategy: build a verify wrapper directly via WarmWithVerifyCore,
        // wiring the WARM delegate to a FROZEN snapshot (we capture a result
        // up front and replay it forever) while the FRESH delegate runs the
        // real stateless formatter. Edit the file between captures so the
        // fresh result genuinely differs from the frozen warm one.
        //
        // This isolates the canary on the comparison/log/invalidate path
        // without depending on FileSystemWatcher races or session-internal
        // implementation details.
        var fixturePath
            = WriteFixture(
                "namespace Foo;\n\npublic class Bar  \n{\n}\n",
                "stale.cs");

        // Capture warm-1 as the daemon's "stale" snapshot.
        var staleResult
            = await FreshFormatAsync(
                fixturePath);

        // Now edit the file so a fresh format will differ.
        await File
            .WriteAllTextAsync(
                fixturePath,
                "namespace Foo;\n\npublic class Baz  \n{\n}\n");

        VerifyStats verifyStats
            = new();

        VerifyLog verifyLog
            = new(
                _verifyLogPath);

        var invalidateInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: FreshFormatAsync,
                    invalidate: () => invalidateInvocationCount++,
                    verifyLog: verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                staleResult));

        var result
            = await wrappedDelegate(
                fixturePath,
                true,
                null,
                CancellationToken.None);

        Assert
            .Equal(
                1L,
                verifyStats.Mismatches);

        Assert
            .Equal(
                1,
                invalidateInvocationCount);

        Assert
            .NotEqual(
                staleResult.FormattedText,
                result.FormattedText);

        Assert
            .True(
                File
                    .Exists(
                        _verifyLogPath));
    }

    private static async Task<DaemonFormatResult> FreshFormatAsync(
        string absolutePath,
        bool checkOnly = true,
        string? workspaceHint = null,
        CancellationToken cancellationToken = default)
    {
        // workspaceHint ignored — verify end-to-end stub uses a single workspace root.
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
                    useWorkspace: true);

        return formatResult
            .Status switch
        {
            FormatStatus.Changed => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: null,
                FormattedText: formatResult.FormattedText,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.Changed,
                Utf8Bom: null),
            FormatStatus.NoChange => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: null,
                FormattedText: formatResult.FormattedText,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.NoChange,
                Utf8Bom: null),
            _ => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: formatResult.ErrorMessage,
                FormattedText: null,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.Errored,
                Utf8Bom: null),
        };
    }

    [Fact]
    public async Task Verify_Counters_Exposed_In_Ping_Response()
    {
        var (
            daemonServer,
            serverTask,
            socketPath,
            verifyStats)
            = await StartServerAsync(
                verifyRate: 1.0);

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            var fixturePath
                = WriteFixture(
                    "namespace Foo;\n\npublic class Bar  \n{\n}\n",
                    "fixture.cs");

            await daemonClient
                .SendAsync(
                    new DaemonRequest(
                        Check: true,
                        Op: DaemonOp.Format,
                        Path: fixturePath,
                        Workspace: null));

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
                    1L,
                    daemonResponse.VerifySampled);

            Assert
                .Equal(
                    0L,
                    daemonResponse.VerifyMismatches);
        }
        finally
        {
            daemonServer
                .Dispose();

            try
            {
                await serverTask
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                5));
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    [Fact]
    public async Task Verify_Rate_One_Over_Existing_Fixtures_Zero_Mismatches()
    {
        var (
            daemonServer,
            serverTask,
            socketPath,
            verifyStats)
            = await StartServerAsync(
                verifyRate: 1.0);

        try
        {
            var daemonClient
                = DaemonClient
                    .FromExplicitPath(
                        socketPath);

            string[] fixtures =
            [
                "namespace Foo;\n\npublic class Bar  \n{\n}\n",
                "using System.IO;\nusing System;\n\nnamespace Foo;\n\npublic class Bar { }\n",
                "namespace Foo;\n\npublic class Bar\n{\n}\n",
                "namespace Foo;\n\npublic class Bar { }\n",
                "namespace Foo;\n\npublic class Bar\n{\n    public void Baz()\n    {\n    }\n}\n",
            ];

            for (
                var i = 0;
                i < fixtures.Length;
                i++)
            {
                var fixturePath
                    = WriteFixture(
                        fixtures[i],
                        $"fixture-{i}.cs");

                var daemonResponse
                    = await daemonClient
                        .SendAsync(
                            new DaemonRequest(
                                Check: true,
                                Op: DaemonOp.Format,
                                Path: fixturePath,
                                Workspace: null));

                Assert
                    .NotEqual(
                        DaemonStatus.Errored,
                        daemonResponse.Status);
            }

            Assert
                .Equal(
                    fixtures.Length,
                    (int)verifyStats
                        .Sampled);

            Assert
                .Equal(
                    0L,
                    verifyStats.Mismatches);
        }
        finally
        {
            daemonServer
                .Dispose();

            try
            {
                await serverTask
                    .WaitAsync(
                        TimeSpan
                            .FromSeconds(
                                5));
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    private async Task<(DaemonServer Server, Task ServerTask, string SocketPath, VerifyStats Stats)> StartServerAsync(
        double verifyRate)
    {
        var socketPath
            = Path
                .Combine(
                    _tempDir,
                    "e2e.sock");

        VerifyStats verifyStats
            = new();

        VerifyLog verifyLog
            = new(
                _verifyLogPath);

        _workspaceSession
            = new WorkspaceSession(
                _tempDir);

        var formatDelegate
            = DaemonFormatter
                .WarmWithVerify(
                    verifyLog: verifyLog,
                    verifyRate: verifyRate,
                    verifyStats: verifyStats,
                    workspaceSession: _workspaceSession);

        DaemonServer daemonServer
            = new(
                formatDelegate: formatDelegate,
                socketPath: socketPath,
                verifyInfo: () => (verifyStats.Sampled, verifyStats.Mismatches),
                workspaceRoot: _tempDir);

        var task
            = daemonServer
                .RunAsync(
                    _cts.Token);

        using CancellationTokenSource cancellationTokenSource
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
                    cancellationTokenSource.Token);
        }

        return (
            daemonServer,
            task,
            socketPath,
            verifyStats);
    }

    private string WriteFixture(
        string contents,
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
                contents);

        return path;
    }
}
