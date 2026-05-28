using Csf.Cli;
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
    private readonly string _tempDir;

    private readonly WorkspaceSession _session;

    public WorkspaceSessionInvalidateTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-session-invalidate-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempDir);

        _session
            = new WorkspaceSession(
                _tempDir);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);

        _session
            .Dispose();

        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(
                _tempDir,
                recursive: true);
        }
    }

    [Fact]
    public void Invalidate_Is_Idempotent_On_A_Never_Loaded_Session()
    {
        // The escape hatch must be safe to call before EnsureFresh has run —
        // op:reload from a brand-new daemon client should not crash.
        _session
            .Invalidate();

        Assert.Null(
            _session
                .LoadedAt);
    }

    [Fact]
    public void Invalidate_Clears_The_LoadedAt_Snapshot()
    {
        // After EnsureFresh the session has a non-null LoadedAt; Invalidate drops it.
        // The NEXT EnsureFresh call would perform a fresh LoadSession() — that's the
        // observable consequence the daemon's op:reload promises.
        _session
            .EnsureFresh();

        Assert.NotNull(
            _session
                .LoadedAt);

        _session
            .Invalidate();

        Assert.Null(
            _session
                .LoadedAt);
    }

    [Fact]
    public void Invalidate_After_Dispose_Throws_ObjectDisposedException()
    {
        // The session's other public mutators (EnsureFresh) throw ObjectDisposedException
        // after Dispose. Invalidate must match that contract — a daemon that has begun
        // shutting down must not silently absorb a stray op:reload.
        _session
            .Dispose();

        Assert.Throws<ObjectDisposedException>(
            _session.Invalidate);
    }
}
