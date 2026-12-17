using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Unit tests for <see cref="WorkspaceSession.Invalidate"/>: the escape hatch wired
/// to the daemon's <c>op:reload</c> handler. Tested in isolation (no server harness)
/// because the contract is purely about local state — the integration wiring through
/// <see cref="DaemonServer.HandleReload"/> is exercised by the broader daemon suite.
/// </summary>
public class WorkspaceSessionInvalidateTests
    : IDisposable
{
    private readonly WorkspaceSession _session;

    private readonly string _tempDir;

    public WorkspaceSessionInvalidateTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-session-invalidate-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                _tempDir);

        _session
            = new WorkspaceSession(
                _tempDir);
    }

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        _session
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
    public void Invalidate_After_Dispose_Throws_ObjectDisposedException()
    {
        // The session's other public mutators (Snapshot) throw ObjectDisposedException
        // after Dispose. Invalidate must match that contract — a daemon that has begun
        // shutting down must not silently absorb a stray op:reload.
        _session
            .Dispose();

        Assert
            .Throws<ObjectDisposedException>(
                _session
                    .Invalidate);
    }

    [Fact]
    public void Invalidate_Clears_The_LoadedAt_Snapshot()
    {
        // After Snapshot the session has a non-null LoadedAt; Invalidate drops it.
        // The NEXT Snapshot call would perform a fresh LoadSession() — that's the
        // observable consequence the daemon's op:reload promises. Peek post-invalidate
        // via LastLoadedAtOrNull so the assertion sees the cleared state instead of
        // forcing an immediate re-load.
        _session
            .Snapshot();

        Assert
            .NotNull(
                _session
                    .LastLoadedAtOrNull);

        _session
            .Invalidate();

        Assert
            .Null(
                _session
                    .LastLoadedAtOrNull);
    }

    [Fact]
    public void Invalidate_Is_Idempotent_On_A_Never_Loaded_Session()
    {
        // The escape hatch must be safe to call before Snapshot has run —
        // op:reload from a brand-new daemon client should not crash. Peek via
        // LastLoadedAtOrNull so the assertion does NOT force a load — that
        // would defeat the test's "never loaded" premise.
        _session
            .Invalidate();

        Assert
            .Null(
                _session
                    .LastLoadedAtOrNull);
    }
}
