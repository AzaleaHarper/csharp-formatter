using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// End-to-end concurrency invariants for the multi-workspace daemon under the
/// Phase 4 RW lock: many concurrent format requests on the SAME workspace must
/// produce byte-identical output relative to the sequential baseline, even
/// under op:reload pressure.
/// </summary>
public class WorkspaceSessionPoolConcurrencyTests
    : IDisposable
{
    private const string SourceWithTrailingSpaces
        = "namespace Foo;\n\npublic class Bar  \n{\n    public void Baz()  \n    {\n    }\n}\n";

    private readonly string _sourcePath;

    private readonly string _tempDir;

    public WorkspaceSessionPoolConcurrencyTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-pool-concurrency-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _sourcePath
            = Path
                .Combine(
                    _tempDir,
                    "Bar.cs");

        File
            .WriteAllText(
                _sourcePath,
                SourceWithTrailingSpaces);

        // Drop an empty .sln so _tempDir is unambiguously the workspace root. With
        // WalkUp now total (daemon-default spec §4) the bare directory would pool
        // anyway, but the marker keeps the fixture explicit and matches the pattern
        // in DaemonMultiWorkspaceE2ETests.MakeWorkspace.
        File
            .WriteAllText(
                Path
                    .Combine(
                        _tempDir,
                        "All.sln"),
                string.Empty);
    }

    [Fact]
    public async Task Concurrent_SameWorkspace_Format_ProducesByteIdenticalOutput()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var formatDelegate
            = DaemonFormatter
                .MultiWorkspaceWarm(
                    workspaceSessionPool);

        var daemonFormatResult
            = await FormatOnceAsync(
                _sourcePath,
                formatDelegate);

        Assert
            .Equal(
                DaemonFormatStatus.Changed,
                daemonFormatResult.Status);

        Assert
            .NotNull(
                daemonFormatResult.FormattedText);

        var concurrentResults
            = await Task
                .WhenAll(
                    Enumerable
                        .Range(
                            0,
                            100)
                        .Select(
                            _ => FormatOnceAsync(_sourcePath, formatDelegate)));

        foreach (var concurrentResult in concurrentResults)
        {
            Assert
                .Equal(
                    daemonFormatResult.Status,
                    concurrentResult.Status);

            Assert
                .Equal(
                    daemonFormatResult.FormattedText,
                    concurrentResult.FormattedText);
        }

        // Regression guard: confirm the pool was actually exercised. WalkUp is
        // total (daemon-default spec §4), so _tempDir is acquired once and shared
        // by all 100 concurrent formats — SessionCount must be exactly 1, proving
        // the byte-identical assertion above ran through the real pooled path.
        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);
    }

    [Fact]
    public async Task Concurrent_SameWorkspace_With_Reload_Pressure()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var formatDelegate
            = DaemonFormatter
                .MultiWorkspaceWarm(
                    workspaceSessionPool);

        var daemonFormatResult
            = await FormatOnceAsync(
                _sourcePath,
                formatDelegate);

        // Guarantee at least one reload lands during the concurrent window — the
        // background reload loop's first Invalidate could otherwise happen AFTER
        // all 50 formats complete on a fast machine, which would leave LoadCount
        // at 1 and fail the InRange assertion below.
        workspaceSessionPool
            .Invalidate(
                _tempDir);

        using CancellationTokenSource cancellationTokenSource
            = new(
                TimeSpan
                    .FromSeconds(
                        5));

        var task
            = Task
                .Run(
                    async () =>
                        {
                            while (!cancellationTokenSource
                                .Token
                                .IsCancellationRequested)
                            {
                                workspaceSessionPool
                                    .Invalidate(
                                        _tempDir);

                                await Task
                                    .Delay(
                                        50,
                                        cancellationTokenSource.Token);
                            }
                        });

        var concurrentResults
            = await Task
                .WhenAll(
                    Enumerable
                        .Range(
                            0,
                            50)
                        .Select(
                            _ => FormatOnceAsync(_sourcePath, formatDelegate)));

        cancellationTokenSource
            .Cancel();

        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
            // Expected.
        }

        foreach (var concurrentResult in concurrentResults)
        {
            Assert
                .NotEqual(
                    DaemonFormatStatus.Errored,
                    concurrentResult.Status);

            Assert
                .Equal(
                    daemonFormatResult.Status,
                    concurrentResult.Status);

            Assert
                .Equal(
                    daemonFormatResult.FormattedText,
                    concurrentResult.FormattedText);
        }

        // Regression guard: confirm the pool was actually exercised AND reloads
        // happened. The spec mandates 1 < LoadCount < 50 — at least one Invalidate
        // took effect (so the session reloaded), but not every request triggered
        // one (which would mean the snapshot path didn't amortize at all).
        Assert
            .Equal(
                1,
                workspaceSessionPool
                    .Snapshot()
                    .SessionCount);

        var workspaceSession
            = workspaceSessionPool
                .GetSessionForTesting(
                    _tempDir);

        Assert
            .NotNull(
                workspaceSession);

        Assert
            .InRange(
                workspaceSession.LoadCountForTesting,
                2,
                49);
    }

    private static async Task<DaemonFormatResult> FormatOnceAsync(
        string absolutePath,
        Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>>
            formatDelegate)
        => await formatDelegate(
            absolutePath,
            false,
            null,
            CancellationToken.None);

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        try
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
        catch
        {
            // Best-effort.
        }
    }
}
