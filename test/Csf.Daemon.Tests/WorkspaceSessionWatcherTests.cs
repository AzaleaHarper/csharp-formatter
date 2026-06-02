using Csf.Cli;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pins the eager-invalidation contract for <see cref="WorkspaceSession"/>'s
/// internal <see cref="FileSystemWatcher"/> (closes the slice of #154 that
/// addresses sibling-file detection). The watcher pro-actively drops
/// <c>_state</c> when a watched extension (.cs / .csproj / .editorconfig)
/// changes anywhere in the workspace, so the next request reloads without
/// waiting for an explicit mtime check to fire.
/// </summary>
/// <remarks>
/// FSW events are asynchronous and platform-flavoured: this suite uses a
/// generous wait + retry loop on the observable property (<c>LastLoadedAtOrNull</c>
/// becoming null) rather than asserting on a tight time bound. The mtime
/// poll fallback is still tested by the existing
/// <c>WorkspaceSessionTests</c> harness — this suite covers only what the
/// new eager-watcher path adds.
/// </remarks>
public sealed class WorkspaceSessionWatcherTests
    : IDisposable
{
    private static readonly TimeSpan WatcherSettleTimeout
        = TimeSpan.FromSeconds(
            3);

    private readonly WorkspaceSession _session;

    private readonly string _tempDir;

    public WorkspaceSessionWatcherTests()
    {
        _tempDir
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-session-watcher-{Guid.NewGuid():N}");

        Directory.CreateDirectory(
            _tempDir);

        _session
            = new WorkspaceSession(
                _tempDir);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(
            this);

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
    public async Task Watcher_Ignores_Unrelated_Extensions()
    {
        // The watcher must NOT fire on extensions outside the tracked set
        // (.cs, .csproj, .editorconfig). A README.md write should leave the
        // session loaded.
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File.WriteAllText(
            Path.Combine(
                _tempDir,
                "README.md"),
            "# unrelated");

        // Give the watcher a moment in case it WERE going to fire spuriously,
        // then assert LastLoadedAtOrNull is still non-null. Peek rather than
        // Snapshot so we don't auto-reload and mask a watcher misfire.
        await Task.Delay(
            300);

        Assert.NotNull(
            _session
                .LastLoadedAtOrNull);
    }

    private async Task WaitForLoadedAsync()
    {
        // Wait until LastLoadedAtOrNull has settled to a non-null value. File-only
        // mode sets a real LoadedAt even though WorkspaceModel is null, so this is
        // robust across both real-project and tempdir paths. Peek-only — Snapshot
        // would force a load and short-circuit the test's observation window.
        using CancellationTokenSource timeout
            = new(
                WatcherSettleTimeout);

        while (_session
                .LastLoadedAtOrNull is null)
        {
            await Task.Delay(
                10,
                timeout
                    .Token);
        }
    }

    [Fact]
    public async Task Watcher_Invalidates_On_New_Cs_File()
    {
        // Trigger a first load so LastLoadedAtOrNull becomes non-null + the watcher
        // starts. Writing a .cs file into the (now-watched) workspace must drop the
        // cached state — observable via LastLoadedAtOrNull going null without the
        // test having to call Invalidate() itself.
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File.WriteAllText(
            Path.Combine(
                _tempDir,
                "Sibling.cs"),
            "namespace Sibling { class S { } }");

        var observed
            = await WaitForInvalidationAsync();

        Assert.True(
            observed,
            """WorkspaceFingerprint/LastLoadedAtOrNull did not become null within the watcher settle window — the FSW eager-invalidation path did not fire (or the platform's watcher dropped the event).""");
    }

    private async Task<bool> WaitForInvalidationAsync()
    {
        using CancellationTokenSource timeout
            = new(
                WatcherSettleTimeout);

        try
        {
            while (_session
                    .LastLoadedAtOrNull is not null)
            {
                await Task.Delay(
                    25,
                    timeout
                        .Token);
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [Fact]
    public async Task Watcher_Invalidates_On_New_EditorConfig()
    {
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File.WriteAllText(
            Path.Combine(
                _tempDir,
                ".editorconfig"),
            "[*.cs]\nindent_size = 2\n");

        var observed
            = await WaitForInvalidationAsync();

        Assert.True(
            observed,
            """Adding a .editorconfig did not trigger eager invalidation — this is the case the warm-path resolver-staleness limitation covers, and the slice of #154 the watcher closes.""");
    }
}
