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

    private readonly string _tempDir;

    private readonly string _sourcePath;

    public WorkspaceSessionPoolConcurrencyTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-pool-concurrency-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _sourcePath
            = Path.Combine(
                _tempDir,
                "Bar.cs");

        File
            .WriteAllText(
                _sourcePath,
                SourceWithTrailingSpaces);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);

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

    [Fact]
    public async Task Concurrent_SameWorkspace_Format_ProducesByteIdenticalOutput()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var baseline
            = await FormatOnceAsync(
                workspaceSessionPool,
                _sourcePath);

        Assert.Equal(
            DaemonFormatStatus.Changed,
            baseline
                .Status);

        Assert.NotNull(
            baseline
                .FormattedText);

        var concurrentResults
            = await Task.WhenAll(
                Enumerable
                    .Range(
                        0,
                        100)
                    .Select(
                        _ => FormatOnceAsync(
                            workspaceSessionPool,
                            _sourcePath)));

        foreach (var concurrentResult in concurrentResults)
        {
            Assert.Equal(
                baseline
                    .Status,
                concurrentResult
                    .Status);

            Assert.Equal(
                baseline
                    .FormattedText,
                concurrentResult
                    .FormattedText);
        }
    }

    [Fact]
    public async Task Concurrent_SameWorkspace_With_Reload_Pressure()
    {
        using WorkspaceSessionPool workspaceSessionPool
            = new();

        var baseline
            = await FormatOnceAsync(
                workspaceSessionPool,
                _sourcePath);

        using var cancellationTokenSource
            = new CancellationTokenSource(
                TimeSpan.FromSeconds(5));

        var reloadTask
            = Task.Run(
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
                                cancellationTokenSource
                                    .Token);
                    }
                });

        var concurrentResults
            = await Task.WhenAll(
                Enumerable
                    .Range(
                        0,
                        50)
                    .Select(
                        _ => FormatOnceAsync(
                            workspaceSessionPool,
                            _sourcePath)));

        cancellationTokenSource
            .Cancel();

        try
        {
            await reloadTask;
        }
        catch (OperationCanceledException)
        {
            // Expected.
        }

        foreach (var concurrentResult in concurrentResults)
        {
            Assert.NotEqual(
                DaemonFormatStatus.Errored,
                concurrentResult
                    .Status);

            Assert.Equal(
                baseline
                    .Status,
                concurrentResult
                    .Status);

            Assert.Equal(
                baseline
                    .FormattedText,
                concurrentResult
                    .FormattedText);
        }
    }

    private static async Task<DaemonFormatResult> FormatOnceAsync(
        WorkspaceSessionPool workspaceSessionPool,
        string absolutePath)
    {
        var multiWorkspaceWarm
            = DaemonFormatter.MultiWorkspaceWarm(
                workspaceSessionPool);

        return await multiWorkspaceWarm(
            absolutePath,
            /* checkOnly: */ false,
            /* workspaceHint: */ null,
            CancellationToken.None);
    }
}
