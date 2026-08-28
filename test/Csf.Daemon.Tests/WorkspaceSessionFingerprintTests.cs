using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pins the contract for <see cref="WorkspaceSnapshot.WorkspaceFingerprint"/> — the
/// per-session cached fingerprint that <see cref="DaemonFormatter"/> forwards on
/// every warm format request without re-walking the workspace (closes #185).
///
/// Heavy integration (asserting a non-null fingerprint after Snapshot loads a
/// real project) was attempted but proved brittle in this test harness — a
/// tempdir-hosted Tiny.csproj loads as FileOnly mode (no .sln ancestor for
/// SolutionLocator to descend from a file path). The "happy" warm-path is
/// instead covered transitively by the existing <c>WorkspaceSessionTests</c>
/// daemon-server suite + the <c>Csf.GoldenTests</c> byte-identical guard.
/// </summary>
public sealed class WorkspaceSessionFingerprintTests
    : IDisposable
{
    private readonly WorkspaceSession _session;

    private readonly string _tempDir;

    public WorkspaceSessionFingerprintTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-session-fingerprint-{Guid.NewGuid():N}");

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

        if (Directory.Exists(_tempDir))
        {
            Directory
                .Delete(
                    _tempDir,
                    recursive: true);
        }
    }

    [Fact]
    public void WorkspaceFingerprint_Is_Null_Before_Any_Load()
    {
        // The session is freshly constructed; no LoadSession has been called.
        // WorkspaceFingerprint must report null — there is no workspace yet to
        // hash, and the daemon's warm publish path forwards this null directly
        // to SemanticModelProvider.SetActiveWorkspace. Peek via LastSnapshotOrNull
        // so the assertion does NOT force a load — that would defeat the test.
        Assert
            .Null(
                _session
                    .LastSnapshotOrNull
                    ?.WorkspaceFingerprint);
    }

    [Fact]
    public void WorkspaceFingerprint_Is_Null_In_File_Only_Mode()
    {
        // Snapshot runs on a tempdir with no enclosing .sln/.csproj — ProjectLoader
        // returns LoadResult.FileOnly (Model: null) and LoadSession's null-guard
        // sets WorkspaceFingerprint to null. The daemon then publishes null, and
        // FormatRunner's refuseToCache invariant fires for CrossFile rules.
        Assert
            .Null(
                _session
                    .Snapshot()
                    .WorkspaceFingerprint);
    }

    [Fact]
    public void WorkspaceFingerprint_Stays_Null_Through_Invalidate_Cycle()
    {
        // Resilience: a no-op invalidate cycle on a file-only session leaves
        // WorkspaceFingerprint at null. Earlier daemon-polish (#187) pinned
        // Invalidate's idempotence on LoadedAt; this is its fingerprint sibling.
        // The post-invalidate read peeks via LastSnapshotOrNull so it doesn't
        // immediately re-load — we want to observe the cleared state, not
        // a second fresh load.
        _session
            .Snapshot();

        _session
            .Invalidate();

        Assert
            .Null(
                _session
                    .LastSnapshotOrNull
                    ?.WorkspaceFingerprint);
    }
}
