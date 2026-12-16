using System.Text.Json;
using Xunit;

namespace Csf.Cli.Tests;

public class VerifyLogTests
    : IDisposable
{
    private readonly string _tempStateDirectory;

    public VerifyLogTests()
        => _tempStateDirectory
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-verifylog-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempStateDirectory))
        {
            Directory
                .Delete(
                    _tempStateDirectory,
                    recursive: true);
        }

        GC
            .SuppressFinalize(
                this);
    }

    [Fact]
    public async Task WriteAsync_Appends_One_Json_Line_Per_Call()
    {
        var logFilePath
            = Path
                .Combine(
                    _tempStateDirectory,
                    "csf",
                    "verify-mismatches.log");

        VerifyLog verifyLog
            = new(
                logFilePath);

        await verifyLog
            .WriteAsync(
                NewEntry(
                    "/a.cs"),
                CancellationToken.None);

        await verifyLog
            .WriteAsync(
                NewEntry(
                    "/b.cs"),
                CancellationToken.None);

        await verifyLog
            .WriteAsync(
                NewEntry(
                    "/c.cs"),
                CancellationToken.None);

        var lines
            = await File
                .ReadAllLinesAsync(
                    logFilePath);

        Assert
            .Equal(
                3,
                lines.Length);

        var firstEntry
            = JsonSerializer
                .Deserialize(
                    lines[0],
                    VerifyMismatchJsonContext
                        .Default
                        .VerifyMismatchEntry);

        Assert
            .Equal(
                "/a.cs",
                firstEntry!.FilePath);
    }

    [Fact]
    public async Task WriteAsync_Creates_State_Directory_If_Missing()
    {
        var logFilePath
            = Path
                .Combine(
                    _tempStateDirectory,
                    "csf",
                    "verify-mismatches.log");

        VerifyLog verifyLog
            = new(
                logFilePath);

        await verifyLog
            .WriteAsync(
                NewEntry(
                    "/foo.cs"),
                CancellationToken.None);

        Assert
            .True(
                File
                    .Exists(
                        logFilePath));
    }

    [Fact]
    public async Task WriteAsync_Propagates_OperationCanceledException()
    {
        var logFilePath
            = Path
                .Combine(
                    _tempStateDirectory,
                    "csf",
                    "verify-mismatches.log");

        VerifyLog verifyLog
            = new(
                logFilePath);

        using CancellationTokenSource cancellationTokenSource
            = new();

        await cancellationTokenSource
            .CancelAsync();

        await Assert
            .ThrowsAnyAsync<OperationCanceledException>(
                () =>
                    verifyLog
                        .WriteAsync(
                            new VerifyMismatchEntry(
                                FilePath: "/foo.cs",
                                FirstDiffOffset: 13,
                                FreshStatus: "changed",
                                FreshTextLength: 251,
                                TimestampUtc: "2026-05-30T09:42:11.4837Z",
                                WarmStatus: "changed",
                                WarmTextLength: 247),
                            cancellationTokenSource.Token));
    }

    [Fact]
    public async Task WriteAsync_Starts_A_New_Log_Without_A_Byte_Order_Mark()
    {
        var logFilePath
            = Path
                .Combine(
                    _tempStateDirectory,
                    "csf",
                    "verify-mismatches.log");

        VerifyLog verifyLog
            = new(
                logFilePath);

        await verifyLog
            .WriteAsync(
                NewEntry(
                    "/a.cs"),
                CancellationToken.None);

        var bytes
            = await File
                .ReadAllBytesAsync(
                    logFilePath);

        // The first line of a log of JSON lines must begin with the JSON, not with EF BB BF.
        Assert
            .Equal(
                (byte)'{',
                bytes[0]);
    }

    [Fact]
    public async Task WriteAsync_Survives_Unwritable_Directory()
    {
        // Path inside a file (not a directory) — any write attempt fails;
        // VerifyLog must swallow and not throw.
        var unwritableTarget
            = Path
                .Combine(
                    _tempStateDirectory,
                    "blocker.txt");

        Directory
            .CreateDirectory(
                _tempStateDirectory);

        await File
            .WriteAllTextAsync(
                unwritableTarget,
                "");

        var logFilePath
            = Path
                .Combine(
                    unwritableTarget,
                    "csf",
                    "verify-mismatches.log");

        VerifyLog verifyLog
            = new(
                logFilePath);

        await verifyLog
            .WriteAsync(
                NewEntry(
                    "/foo.cs"),
                CancellationToken.None);
    }

    private static VerifyMismatchEntry NewEntry(
        string filePath)
        => new(
            FilePath: filePath,
            FirstDiffOffset: 13,
            FreshStatus: "changed",
            FreshTextLength: 251,
            TimestampUtc: "2026-05-30T09:42:11.4837Z",
            WarmStatus: "changed",
            WarmTextLength: 247);

    [Fact]
    public async Task WriteAsync_Throws_On_Null_Entry()
    {
        var logFilePath
            = Path
                .Combine(
                    _tempStateDirectory,
                    "csf",
                    "verify-mismatches.log");

        VerifyLog verifyLog
            = new(
                logFilePath);

        await Assert
            .ThrowsAsync<ArgumentNullException>(
                () => verifyLog.WriteAsync(null!, CancellationToken.None));
    }
}
