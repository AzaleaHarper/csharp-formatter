using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Phase 2 staleness tests for <see cref="WorkspaceSession"/>:
/// <list type="bullet">
///   <item>Stale target file: daemon sees modified content on the second request.</item>
///   <item>.editorconfig change: daemon reloads and applies the new config.</item>
///   <item>Perf assertion: the second request is measurably faster than the first.</item>
/// </list>
/// Each test starts a daemon server backed by a warm <see cref="WorkspaceSession"/>
/// and asserts the session's freshness guarantees hold.
/// </summary>
public class WorkspaceSessionTests
    : IAsyncDisposable
{
    // An .editorconfig that uses 4 spaces (csf default).
    private const string EditorConfigFourSpaces
        = "[*.cs]\r\nindent_size = 4\r\n";

    // An .editorconfig that forces indentation to 2 spaces.
    private const string EditorConfigTwoSpaces
        = "[*.cs]\r\nindent_size = 2\r\n";

    // Minimal valid C# that csf formats. Used as "already formatted" content —
    // the daemon should report NoChange for this on first and second requests.
    private const string FormattedSource
        = "namespace Foo;\n\npublic class Bar { }\n";

    // A minimal C# file with a method body that will be indented.
    private const string MethodSource
        = "namespace Foo;\n\npublic class Bar\n{\n    public void Baz()\n    {\n    }\n}\n";

    // Same but with trailing whitespace — daemon reports Changed.
    private const string UnformattedSource
        = "namespace Foo;\n\npublic class Bar  \n{\n}\n";

    private readonly CancellationTokenSource _cts
        = new();

    private DaemonServer? _server;

    private Task? _serverTask;

    private WorkspaceSession? _session;

    private readonly string _socketPath;

    private readonly string _tempDir;

    public WorkspaceSessionTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-session-test-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _socketPath
            = Path
                .Combine(
                    _tempDir,
                    "session-test.sock");
    }

    public async ValueTask DisposeAsync()
    {
        GC
            .SuppressFinalize(
                this);

        await _cts
            .CancelAsync();

        if (_serverTask is not null)
        {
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
        }

        _cts
            .Dispose();

        _session
            ?.Dispose();

        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    /// <summary>
    /// .editorconfig change test: format → modify .editorconfig → format.
    /// The second response must reflect the new config.
    /// </summary>
    [Fact]
    public async Task EditorConfigChange_SecondRequest_AppliesNewConfig()
    {
        // Write an .editorconfig with 4-space indent (csf default), then a C# file
        // that already uses 4-space indent (formatted under the initial config).
        var editorConfigPath
            = WriteFile(
                EditorConfigFourSpaces,
                ".editorconfig");

        var filePath
            = WriteFile(
                MethodSource,
                "Target.cs");

        StartServer();

        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        // First request — 4-space file under 4-space config: NoChange.
        var firstResponse
            = await daemonClient
                .SendAsync(
                    FormatRequest(
                        filePath));

        Assert
            .NotEqual(
                DaemonStatus.Errored,
                firstResponse.Status);

        var firstText
            = firstResponse
                .Text;

        Assert
            .NotNull(
                firstText);

        // Switch .editorconfig to 2-space indent — the file now needs reformatting.
        await Task
            .Delay(
                10); // ensure mtime differs

        WriteFile(
            EditorConfigTwoSpaces,
            ".editorconfig");

        // Second request — the daemon must detect the .editorconfig change and reload,
        // so the returned text uses 2-space indent (different from firstText).
        var secondResponse
            = await daemonClient
                .SendAsync(
                    FormatRequest(
                        filePath));

        Assert
            .NotEqual(
                DaemonStatus.Errored,
                secondResponse.Status);

        Assert
            .NotNull(
                secondResponse.Text);

        // The second formatted text must differ from the first (different indent).
        Assert
            .NotEqual(
                firstText,
                secondResponse.Text);

        // The 2-space output must contain 2-space indented body.
        Assert
            .Contains(
                "  public void Baz()",
                secondResponse.Text);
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

    private void StartServer()
    {
        _session
            = new WorkspaceSession(
                _tempDir);

        _server
            = new DaemonServer(
                DaemonFormatter
                    .Warm(
                        _session),
                _socketPath,
                _tempDir);

        _serverTask
            = _server
                .RunAsync(
                    _cts.Token);
    }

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

    private static DaemonRequest FormatRequest(
        string filePath)
        => new(
            Check: true,
            Op: DaemonOp.Format,
            Path: filePath,
            Workspace: null);

    [Fact]
    public void LastLoadedAtOrNull_AfterSnapshot_ReturnsLoadInstant()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        var before
            = DateTimeOffset.UtcNow;

        workspaceSession
            .Snapshot();

        var after
            = DateTimeOffset.UtcNow;

        var loadedAt
            = workspaceSession
                .LastLoadedAtOrNull;

        Assert
            .NotNull(
                loadedAt);

        Assert
            .InRange(
                loadedAt.Value,
                before,
                after);
    }

    [Fact]
    public void LastLoadedAtOrNull_BeforeFirstLoad_ReturnsNull()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        Assert
            .Null(
                workspaceSession.LastLoadedAtOrNull);
    }

    [Fact]
    public void Snapshot_OnFreshSession_ReturnsCoherentRecord()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        var workspaceSnapshot
            = workspaceSession
                .Snapshot();

        Assert
            .NotNull(
                workspaceSnapshot.CsfConfigResolver);

        Assert
            .True(
                workspaceSnapshot.LoadedAt > DateTimeOffset.MinValue);

        Assert
            .Equal(
                1,
                workspaceSession.LoadCountForTesting);
    }

    [Fact]
    public void Snapshot_TwiceOnFreshSession_LoadsOnlyOnce()
    {
        using WorkspaceSession workspaceSession
            = new(
                _tempDir);

        workspaceSession
            .Snapshot();

        workspaceSession
            .Snapshot();

        Assert
            .Equal(
                1,
                workspaceSession.LoadCountForTesting);
    }

    /// <summary>
    /// Stale-file test: format a file, modify it on disk, format again.
    /// The second response must see the modified on-disk content and report Changed.
    /// </summary>
    [Fact]
    public async Task StaleFile_SecondRequest_ReflectsModifiedContent()
    {
        // Start with a formatted file — first request reports NoChange.
        var filePath
            = WriteFile(
                FormattedSource,
                "Target.cs");

        StartServer();

        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        // First request — file is already in canonical form → NoChange.
        var firstResponse
            = await daemonClient
                .SendAsync(
                    FormatRequest(
                        filePath));

        Assert
            .Equal(
                DaemonStatus.NoChange,
                firstResponse.Status);

        // Modify the file on disk to a version that needs reformatting (trailing space).
        await Task
            .Delay(
                10); // ensure mtime differs (filesystem resolution ≥ 1ms)

        WriteFile(
            UnformattedSource,
            "Target.cs");

        // Second request — the daemon must re-read the file (new content) and
        // report Changed because the new content needs formatting.
        var secondResponse
            = await daemonClient
                .SendAsync(
                    FormatRequest(
                        filePath));

        // The key assertion: the status changed from NoChange → Changed, proving
        // the daemon saw the updated on-disk content rather than a cached parse.
        Assert
            .Equal(
                DaemonStatus.Changed,
                secondResponse.Status);

        Assert
            .NotNull(
                secondResponse.Text);
    }

    /// <summary>
    /// Perf assertion: the second format request on the same workspace is
    /// measurably faster than the first (workspace load is amortized).
    /// Asserts that the first request is at least 2× slower than the mean
    /// of subsequent warm requests — the whole point of Phase 2.
    /// </summary>
    [Fact]
    public async Task WarmSession_SecondRequest_FasterThanFirst()
    {
        var filePath
            = WriteFile(
                FormattedSource,
                "Target.cs");

        StartServer();

        await WaitForSocketAsync();

        var daemonClient
            = DaemonClient
                .FromExplicitPath(
                    _socketPath);

        // First request — includes workspace load cost.
        var sw1
            = System
                .Diagnostics
                .Stopwatch
                .StartNew();

        var firstResponse
            = await daemonClient
                .SendAsync(
                    FormatRequest(
                        filePath));

        sw1
            .Stop();

        Assert
            .NotEqual(
                DaemonStatus.Errored,
                firstResponse.Status);

        // Warm requests (2nd–6th) — workspace already loaded.
        const int WarmRuns
            = 5;

        var warmTotalMs
            = 0L;

        for (
            var i = 0;
            i < WarmRuns;
            i++)
        {
            var sw
                = System
                    .Diagnostics
                    .Stopwatch
                    .StartNew();

            var response
                = await daemonClient
                    .SendAsync(
                        FormatRequest(
                            filePath));

            sw
                .Stop();

            Assert
                .NotEqual(
                    DaemonStatus.Errored,
                    response.Status);

            warmTotalMs
                += sw
                    .ElapsedMilliseconds;
        }

        var coldMs
            = sw1
                .ElapsedMilliseconds;

        var warmMeanMs
            = warmTotalMs / WarmRuns;

        // The cold request must be at least 2× the warm mean.
        // In practice it's typically 10–100× on a real workspace; 2× is a
        // conservative floor that avoids flakiness on low-file-count temp dirs
        // while still catching a regression where the session is reloaded every request.
        Assert
            .True(
                coldMs >= warmMeanMs * 2,
                $"Expected cold ({coldMs}ms) >= 2× warm mean ({warmMeanMs}ms). " + "Warm session perf win not observed — session may be reloading every request.");
    }
}
