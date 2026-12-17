using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pins the eager-invalidation contract for <see cref="WorkspaceSession"/>'s
/// internal <see cref="FileSystemWatcher"/>: it drops the session's state when a
/// project input (a <c>.csproj</c>, an <c>.editorconfig</c>, ...) changes anywhere in the
/// workspace, so the next request reloads without waiting for the per-use check.
/// <para>
/// A <c>.cs</c> write is deliberately NOT a trigger: runs write formatted sources back by
/// the hundred, and a reload on each would load the workspace again and again, mid-run;
/// see <c>WorkspaceSession.IsProjectInput</c>.
/// <see cref="Watcher_Does_Not_Invalidate_On_Cs_Write"/> and
/// <see cref="Watcher_Does_Not_Reload_On_Cs_Write_Storm"/> pin that.
/// </para>
/// </summary>
/// <remarks>
/// FSW events are asynchronous and platform-flavoured: this suite uses a
/// generous wait + retry loop on the observable property (<c>LastLoadedAtOrNull</c>
/// becoming null) rather than asserting on a tight time bound. The per-use check is
/// covered by <c>WorkspaceSessionFreshnessTests</c>; this suite covers only what the
/// watcher adds.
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

        _session.Dispose();

        if (Directory.Exists(
            _tempDir))
        {
            Directory.Delete(
                _tempDir,
                recursive: true);
        }
    }

    [Fact]
    public async Task Watcher_Does_Not_Invalidate_On_Cs_Write()
    {
        // A .cs write must NOT drop the state from the watcher: runs write formatted .cs files
        // back to disk, and watching .cs would storm the session with reloads against those
        // very writes. Sources are the next use's check to compare.
        _session.Snapshot();

        await WaitForLoadedAsync();

        File.WriteAllText(
            Path.Combine(
                _tempDir,
                "Sibling.cs"),
            "namespace Sibling { class S { } }");

        // Give the watcher a window to fire (if it WERE going to, spuriously), then
        // assert the session is still loaded. Peek rather than Snapshot so we don't
        // auto-reload and mask a watcher misfire — same shape as the README.md test.
        await Task.Delay(
            300);

        Assert.NotNull(
            _session.LastLoadedAtOrNull);
    }

    [Fact]
    public async Task Watcher_Does_Not_Reload_On_Cs_Write_Storm()
    {
        // A run writes the formatted .cs files back to disk. Simulate a multi-file batch by
        // rewriting several .cs files under the (watched) workspace root and assert the warm
        // session does NOT reload — LoadCountForTesting must stay at 1 (an edited source is
        // folded into the model by the next use, never a reload; a NEW source file is a reload,
        // so the files exist before the first load). A .csproj rewrite in the SAME harness
        // SHOULD still reload, proving the watcher is narrowed, not deafened.
        WriteSeveralCsFiles();

        _session.Snapshot();

        await WaitForLoadedAsync();

        Assert.Equal(
            1,
            _session.LoadCountForTesting);

        WriteSeveralCsFiles();

        // Let any (errant) FSW events drain. If a .cs event WERE invalidating, the peek
        // below would observe a null LastLoadedAtOrNull and the re-Snapshot would reload.
        await Task.Delay(
            300);

        Assert.NotNull(
            _session.LastLoadedAtOrNull);

        // The decisive probe: re-Snapshot and confirm it served the cache (no reload).
        _session.Snapshot();

        Assert.Equal(
            1,
            _session.LoadCountForTesting);

        // Now a .csproj write MUST invalidate → the next Snapshot reloads (→ 2).
        File.WriteAllText(
            Path.Combine(
                _tempDir,
                "Storm.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");

        var observedCsprojInvalidation
            = await WaitForInvalidationAsync();

        Assert.True(
            observedCsprojInvalidation,
            """A .csproj write in the storm harness did not invalidate — the watcher must still react to project edits even though it ignores the .cs write-storm.""");

        _session.Snapshot();

        Assert.Equal(
            2,
            _session.LoadCountForTesting);
    }

    private void WriteSeveralCsFiles()
    {
        for (
            var i = 0;
            i < 20;
            i++)
        {
            File.WriteAllText(
                Path.Combine(
                    _tempDir,
                    $"Formatted{i}.cs"),
                $"namespace N{i};\n\npublic class C{i} {{ }}\n");
        }
    }

    [Fact]
    public async Task Watcher_Ignores_Unrelated_Extensions()
    {
        // The watcher must NOT fire on files outside the project inputs. A README.md write
        // should leave the session loaded.
        _session.Snapshot();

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
            _session.LastLoadedAtOrNull);
    }

    [Fact]
    public async Task Watcher_Invalidates_On_New_Csproj()
    {
        // .csproj stays in the watched set: a project edit/add changes the compilation,
        // so the next request must reload. Sibling to the .editorconfig case.
        _session.Snapshot();

        await WaitForLoadedAsync();

        File.WriteAllText(
            Path.Combine(
                _tempDir,
                "Tiny.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");

        var observedInvalidation
            = await WaitForInvalidationAsync();

        Assert.True(
            observedInvalidation,
            """Adding a .csproj did not trigger eager invalidation — .csproj must remain watched (a project edit invalidates the loaded compilation).""");
    }

    [Fact]
    public async Task Watcher_Invalidates_On_New_EditorConfig()
    {
        _session.Snapshot();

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

    private async Task WaitForLoadedAsync()
    {
        // Wait until LastLoadedAtOrNull has settled to a non-null value. File-only
        // mode sets a real LoadedAt even though WorkspaceModel is null, so this is
        // robust across both real-project and tempdir paths. Peek-only — Snapshot
        // would force a load and short-circuit the test's observation window.
        using CancellationTokenSource cancellationTokenSource
            = new(
                WatcherSettleTimeout);

        while (_session.LastLoadedAtOrNull is null)
        {
            await Task.Delay(
                10,
                cancellationTokenSource.Token);
        }
    }

    private async Task<bool> WaitForInvalidationAsync()
    {
        using CancellationTokenSource cancellationTokenSource
            = new(
                WatcherSettleTimeout);

        try
        {
            while (_session.LastLoadedAtOrNull is not null)
            {
                await Task.Delay(
                    25,
                    cancellationTokenSource.Token);
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
