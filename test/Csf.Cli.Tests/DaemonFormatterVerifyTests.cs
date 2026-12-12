using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

public class DaemonFormatterVerifyTests
    : IDisposable
{
    private readonly string _tempStateDirectory;

    private readonly VerifyLog _verifyLog;

    private readonly string _verifyLogPath;

    public DaemonFormatterVerifyTests()
    {
        _tempStateDirectory
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-verifyformatter-test-{Guid.NewGuid():N}");

        _verifyLogPath
            = Path
                .Combine(
                    _tempStateDirectory,
                    "csf",
                    "verify-mismatches.log");

        _verifyLog
            = new VerifyLog(
                _verifyLogPath);
    }

    [Fact]
    public async Task Cancellation_Forwarded_To_Fresh_Path()
    {
        VerifyStats verifyStats
            = new();

        CancellationToken? observedFreshToken
            = null;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        {
                            observedFreshToken
                                = token;

                            return Task
                                .FromResult(
                                    WarmResult(
                                        "same-text"));
                        },
                    invalidate: () =>
                        {
                        },
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "same-text")));

        using CancellationTokenSource cancellationTokenSource
            = new();

        await wrappedDelegate(
            "/foo.cs",
            false,
            null,
            cancellationTokenSource.Token);

        Assert
            .Equal(
                cancellationTokenSource.Token,
                observedFreshToken);
    }

    private static DaemonFormatResult WarmResult(
        string text)
        => ResultWith(DaemonFormatStatus.Changed, text);

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        if (Directory.Exists(_tempStateDirectory))
        {
            Directory
                .Delete(
                    _tempStateDirectory,
                    recursive: true);
        }
    }

    private static DaemonFormatResult ResultWith(
        DaemonFormatStatus status,
        string text)
        => new(
            EndOfLine: null,
            ErrorMessage: null,
            FormattedText: text,
            InsertFinalNewline: null,
            Status: status,
            Utf8Bom: null);

    [Fact]
    public async Task Cancellation_Forwarded_To_Warm_Path()
    {
        VerifyStats verifyStats
            = new();

        CancellationToken? observedToken
            = null;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "fresh-text")),
                    invalidate: () =>
                        {
                        },
                    verifyLog: _verifyLog,
                    verifyRate: 0.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        {
                            observedToken
                                = token;

                            return Task
                                .FromResult(
                                    WarmResult(
                                        "warm-text"));
                        });

        using CancellationTokenSource cancellationTokenSource
            = new();

        await wrappedDelegate(
            "/foo.cs",
            false,
            null,
            cancellationTokenSource.Token);

        Assert
            .Equal(
                cancellationTokenSource.Token,
                observedToken);
    }

    [Fact]
    public async Task Fresh_Path_Throws_Returns_Warm_Does_Not_Increment_Mismatch_Or_Invalidate()
    {
        VerifyStats verifyStats
            = new();

        var invalidateInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        throw new InvalidOperationException("fresh boom"),
                    invalidate: () => invalidateInvocationCount++,
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "warm-text")));

        var daemonFormatResult
            = await wrappedDelegate(
                "/foo.cs",
                false,
                null,
                CancellationToken.None);

        Assert
            .Equal(
                "warm-text",
                daemonFormatResult.FormattedText);

        Assert
            .Equal(
                1,
                verifyStats.Sampled);

        Assert
            .Equal(
                0,
                verifyStats.Mismatches);

        Assert
            .Equal(
                0,
                invalidateInvocationCount);
    }

    [Fact]
    public async Task Mismatch_Returns_Fresh_Increments_Mismatch_Invalidates_Logs()
    {
        VerifyStats verifyStats
            = new();

        var invalidateInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "fresh-text")),
                    invalidate: () => invalidateInvocationCount++,
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "warm-text")));

        var daemonFormatResult
            = await wrappedDelegate(
                "/foo.cs",
                false,
                null,
                CancellationToken.None);

        Assert
            .Equal(
                "fresh-text",
                daemonFormatResult.FormattedText);

        Assert
            .Equal(
                1,
                verifyStats.Sampled);

        Assert
            .Equal(
                1,
                verifyStats.Mismatches);

        Assert
            .Equal(
                1,
                invalidateInvocationCount);

        Assert
            .True(
                File
                    .Exists(
                        _verifyLogPath));

        var lines
            = await File
                .ReadAllLinesAsync(
                    _verifyLogPath);

        Assert
            .Single(
                lines);
    }

    [Fact]
    public async Task OperationCanceledException_From_Fresh_Path_Propagates()
    {
        VerifyStats verifyStats
            = new();

        var invalidateInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        throw new OperationCanceledException(token),
                    invalidate: () => invalidateInvocationCount++,
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "warm-text")));

        using CancellationTokenSource cancellationTokenSource
            = new();

        await cancellationTokenSource
            .CancelAsync();

        await Assert
            .ThrowsAnyAsync<OperationCanceledException>(
                () =>
                    wrappedDelegate(
                        "/foo.cs",
                        false,
                        null,
                        cancellationTokenSource.Token));

        Assert
            .Equal(
                0,
                invalidateInvocationCount);
    }

    [Fact]
    public async Task Rate_One_Always_Samples_Agreement_No_Mismatch()
    {
        VerifyStats verifyStats
            = new();

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "same-text")),
                    invalidate: () =>
                        {
                        },
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "same-text")));

        for (
            var i = 0;
            i < 10;
            i++)
        {
            await wrappedDelegate(
                "/foo.cs",
                false,
                null,
                CancellationToken.None);
        }

        Assert
            .Equal(
                10,
                verifyStats.Sampled);

        Assert
            .Equal(
                0,
                verifyStats.Mismatches);

        Assert
            .False(
                File
                    .Exists(
                        _verifyLogPath));
    }

    [Fact]
    public async Task Rate_Zero_Never_Samples_Behaves_Like_Warm()
    {
        VerifyStats verifyStats
            = new();

        var freshInvocationCount
            = 0;

        var invalidateInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        {
                            freshInvocationCount++;

                            return Task
                                .FromResult(
                                    WarmResult(
                                        "fresh-text"));
                        },
                    invalidate: () => invalidateInvocationCount++,
                    verifyLog: _verifyLog,
                    verifyRate: 0.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                WarmResult(
                                    "warm-text")));

        for (
            var i = 0;
            i < 100;
            i++)
        {
            var daemonFormatResult
                = await wrappedDelegate(
                    "/foo.cs",
                    false,
                    null,
                    CancellationToken.None);

            Assert
                .Equal(
                    "warm-text",
                    daemonFormatResult.FormattedText);
        }

        Assert
            .Equal(
                0,
                verifyStats.Sampled);

        Assert
            .Equal(
                0,
                verifyStats.Mismatches);

        Assert
            .Equal(
                0,
                freshInvocationCount);

        Assert
            .Equal(
                0,
                invalidateInvocationCount);
    }

    [Fact]
    public async Task Texts_Equal_Statuses_Differ_Counts_As_Mismatch()
    {
        VerifyStats verifyStats
            = new();

        var invalidateInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                ResultWith(
                                    DaemonFormatStatus.Changed,
                                    "same-text")),
                    invalidate: () => invalidateInvocationCount++,
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        Task
                            .FromResult(
                                ResultWith(
                                    DaemonFormatStatus.NoChange,
                                    "same-text")));

        var daemonFormatResult
            = await wrappedDelegate(
                "/foo.cs",
                false,
                null,
                CancellationToken.None);

        Assert
            .Equal(
                DaemonFormatStatus.Changed,
                daemonFormatResult.Status);

        Assert
            .Equal(
                1,
                verifyStats.Mismatches);

        Assert
            .Equal(
                1,
                invalidateInvocationCount);
    }

    [Fact]
    public async Task Warm_Path_Throws_Fresh_Never_Runs()
    {
        VerifyStats verifyStats
            = new();

        var freshInvocationCount
            = 0;

        var wrappedDelegate
            = DaemonFormatter
                .WarmWithVerifyCore(
                    freshDelegate: (path, check, workspaceHint, token) =>
                        {
                            freshInvocationCount++;

                            return Task
                                .FromResult(
                                    WarmResult(
                                        "fresh-text"));
                        },
                    invalidate: () =>
                        {
                        },
                    verifyLog: _verifyLog,
                    verifyRate: 1.0,
                    verifyStats: verifyStats,
                    warmDelegate: (path, check, workspaceHint, token) =>
                        throw new InvalidOperationException("warm boom"));

        await Assert
            .ThrowsAsync<InvalidOperationException>(
                () =>
                    wrappedDelegate(
                        "/foo.cs",
                        false,
                        null,
                        CancellationToken.None));

        Assert
            .Equal(
                0,
                freshInvocationCount);

        Assert
            .Equal(
                0,
                verifyStats.Sampled);

        Assert
            .Equal(
                0,
                verifyStats.Mismatches);
    }
}
