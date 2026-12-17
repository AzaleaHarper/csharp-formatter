using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Load-tracking tests for <see cref="WorkspaceSession"/>: a fresh session has no load
/// instant, its first snapshot loads the workspace once and records when, and later
/// snapshots reuse that load.
/// </summary>
public class WorkspaceSessionTests
    : IDisposable
{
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
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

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
                loadedAt
                    .Value,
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
                workspaceSession
                    .LastLoadedAtOrNull);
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
            .Equal(
                1,
                workspaceSnapshot
                    .Version);

        Assert
            .True(
                workspaceSnapshot.LoadedAt > DateTimeOffset.MinValue);

        Assert
            .Equal(
                1,
                workspaceSession
                    .LoadCountForTesting);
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
                workspaceSession
                    .LoadCountForTesting);
    }
}
