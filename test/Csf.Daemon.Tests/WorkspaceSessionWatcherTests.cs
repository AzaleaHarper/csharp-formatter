using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pins the eager-invalidation contract for <see cref="WorkspaceSession"/>'s
/// internal <see cref="FileSystemWatcher"/>. The watcher pro-actively drops
/// <c>_state</c> when a <b>workspace-shaping</b> file (.csproj / .editorconfig)
/// changes anywhere in the workspace, so the next request reloads without
/// waiting for an explicit mtime check to fire — matching the mtime-poll set.
/// <para>
/// A <c>.cs</c> content change is deliberately NOT a trigger (no cross-file rules
/// yet — #181 — and watching <c>.cs</c> would storm the session against the
/// client's own formatted-output writes; see <c>WorkspaceSession.IsWatchedExtension</c>).
/// <see cref="Watcher_Does_Not_Invalidate_On_Cs_Write"/> pins that, and
/// <see cref="Watcher_Does_Not_Reload_On_Cs_Write_Storm"/> pins the batch-write storm fix.
/// </para>
/// </summary>
/// <remarks>
/// FSW events are asynchronous and platform-flavoured: this suite uses a
/// generous wait + retry loop on the observable property (<c>LastLoadedAtOrNull</c>
/// becoming null) rather than asserting on a tight time bound. The mtime
/// poll fallback is still tested by the existing
/// <c>WorkspaceSessionTests</c> harness — this suite covers only what the
/// eager-watcher path adds.
/// </remarks>
public sealed class WorkspaceSessionWatcherTests
    : IDisposable
{
    private static readonly TimeSpan WatcherSettleTimeout
        = TimeSpan
            .FromSeconds(
                3);

    private readonly WorkspaceSession _session;

    private readonly string _tempDir;

    public WorkspaceSessionWatcherTests()
    {
        _tempDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-session-watcher-{Guid.NewGuid():N}");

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
    public async Task Watcher_Does_Not_Invalidate_On_Cs_Write()
    {
        // Inverted contract (was Watcher_Invalidates_On_New_Cs_File): a .cs write must
        // NOT drop the cached state. csf has no cross-file rules yet (#181) and the
        // daemon FORMAT flow has the client write formatted .cs back to disk — watching
        // .cs would storm the session reload against those very writes. The session
        // therefore stays loaded; per-request single-file re-binding (ForSingleTree)
        // already picks up any sibling's new content.
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File
            .WriteAllText(
                Path
                    .Combine(
                        _tempDir,
                        "Sibling.cs"),
                "namespace Sibling { class S { } }");

        // Give the watcher a window to fire (if it WERE going to, spuriously), then
        // assert the session is still loaded. Peek rather than Snapshot so we don't
        // auto-reload and mask a watcher misfire — same shape as the README.md test.
        await Task
            .Delay(
                300);

        Assert
            .NotNull(
                _session
                    .LastLoadedAtOrNull);
    }

    [Fact]
    public async Task Watcher_Does_Not_Reload_On_Cs_Write_Storm()
    {
        // Regression for the reload-storm fix: a run writes the formatted .cs files back to
        // disk. Simulate a multi-file batch by rewriting several .cs files under the (watched)
        // workspace root and assert the warm session does NOT reload — LoadCountForTesting
        // must stay at 1 (an edited source is folded into the model by the next use, never a
        // reload; a NEW source file is a reload, so the files exist before the first load).
        // A .csproj rewrite in the SAME harness SHOULD still reload, proving the watcher is
        // narrowed, not deafened.
        WriteSeveralCsFiles();

        _session
            .Snapshot();

        await WaitForLoadedAsync();

        Assert
            .Equal(
                1,
                _session
                    .LoadCountForTesting);

        WriteSeveralCsFiles();

        // Let any (errant) FSW events drain. If a .cs event WERE invalidating, the peek
        // below would observe a null LastLoadedAtOrNull and the re-Snapshot would reload.
        await Task
            .Delay(
                300);

        Assert
            .NotNull(
                _session
                    .LastLoadedAtOrNull);

        // The decisive probe: re-Snapshot and confirm it served the cache (no reload).
        _session
            .Snapshot();

        Assert
            .Equal(
                1,
                _session
                    .LoadCountForTesting);

        // Now a .csproj write MUST invalidate → the next Snapshot reloads (→ 2).
        File
            .WriteAllText(
                Path
                    .Combine(
                        _tempDir,
                        "Storm.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");

        var observedCsprojInvalidation
            = await WaitForInvalidationAsync();

        Assert
            .True(
                observedCsprojInvalidation,
                """A .csproj write in the storm harness did not invalidate — the watcher must still react to project edits even though it ignores the .cs write-storm.""");

        _session
            .Snapshot();

        Assert
            .Equal(
                2,
                _session
                    .LoadCountForTesting);
    }

    private void WriteSeveralCsFiles()
    {
        for (
            var i = 0;
            i < 20;
            i++)
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            _tempDir,
                            $"Formatted{i}.cs"),
                    $"namespace N{i};\n\npublic class C{i} {{ }}\n");
        }
    }

    [Fact]
    public async Task Watcher_Ignores_Unrelated_Extensions()
    {
        // The watcher must NOT fire on extensions outside the tracked set
        // (.csproj, .editorconfig — .cs is deliberately excluded, see #181). A
        // README.md write should leave the session loaded.
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File
            .WriteAllText(
                Path
                    .Combine(
                        _tempDir,
                        "README.md"),
                "# unrelated");

        // Give the watcher a moment in case it WERE going to fire spuriously,
        // then assert LastLoadedAtOrNull is still non-null. Peek rather than
        // Snapshot so we don't auto-reload and mask a watcher misfire.
        await Task
            .Delay(
                300);

        Assert
            .NotNull(
                _session
                    .LastLoadedAtOrNull);
    }

    [Fact]
    public async Task Watcher_Invalidates_On_New_Csproj()
    {
        // .csproj stays in the watched set: a project edit/add changes the compilation,
        // so the next request must reload. Sibling to the .editorconfig case; together
        // they pin that narrowing IsWatchedExtension to drop .cs did NOT also drop the
        // two workspace-shaping extensions.
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File
            .WriteAllText(
                Path
                    .Combine(
                        _tempDir,
                        "Tiny.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");

        var observedInvalidation
            = await WaitForInvalidationAsync();

        Assert
            .True(
                observedInvalidation,
                """Adding a .csproj did not trigger eager invalidation — .csproj must remain watched (a project edit invalidates the loaded compilation).""");
    }

    [Fact]
    public async Task Watcher_Invalidates_On_New_EditorConfig()
    {
        _session
            .Snapshot();

        await WaitForLoadedAsync();

        File
            .WriteAllText(
                Path
                    .Combine(
                        _tempDir,
                        ".editorconfig"),
                "[*.cs]\nindent_size = 2\n");

        var observed
            = await WaitForInvalidationAsync();

        Assert
            .True(
                observed,
                """Adding a .editorconfig did not trigger eager invalidation — this is the case the warm-path resolver-staleness limitation covers, and the slice of #154 the watcher closes.""");
    }

    private async Task WaitForLoadedAsync()
    {
        // Wait until LastLoadedAtOrNull has settled to a non-null value. File-only
        // mode sets a real LoadedAt even though WorkspaceModel is null, so this is
        // robust across both real-project and tempdir paths. Peek-only — Snapshot
        // would force a load and short-circuit the test's observation window.
        using CancellationTokenSource cancellationTokenSource
            = new(
                WatcherSettleTimeout);

        while (_session
                .LastLoadedAtOrNull is null)
        {
            await Task
                .Delay(
                    10,
                    cancellationTokenSource
                        .Token);
        }
    }

    private async Task<bool> WaitForInvalidationAsync()
    {
        using CancellationTokenSource cancellationTokenSource
            = new(
                WatcherSettleTimeout);

        try
        {
            while (_session
                    .LastLoadedAtOrNull is not null)
            {
                await Task
                    .Delay(
                        25,
                        cancellationTokenSource
                            .Token);
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
