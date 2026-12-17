using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// PTY-driven smoke tests for <c>csf tui</c>. Spawns the real csf
/// binary inside <c>script(1)</c>, which allocates a pseudo-terminal — the
/// only way to exercise the <see cref="Spectre.Console.LiveDisplay"/> +
/// <see cref="Console.ReadKey"/> + exclusivity-mode path. Unit tests via
/// <c>TestConsole</c> bypass <c>LiveDisplay.StartAsync</c> entirely and
/// would not have caught e.g. the <c>AnsiConsole.Ask</c> regression on
/// pressing <c>a</c>.
/// Linux-only: <c>script(1)</c> is util-linux. Other platforms early-return.
/// </summary>
[Collection("Pty")]
public sealed class DaemonTuiPtyTests
    : IClassFixture<DaemonFixture>
{
    private readonly DaemonFixture _daemonFixture;

    public DaemonTuiPtyTests(
        DaemonFixture daemonFixture)
    {
        _daemonFixture
            = daemonFixture;
    }

    [Fact]
    public async Task DaemonTui_PressA_Backspace_Type_Enter_AddsWorkspace()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        var workspaceDir
            = PtyTuiTestHelpers.CreateFakeWorkspace();

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'a',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "Add workspace",
                    stringBuilder,
                    process);

            // Type a wrong prefix, then erase it with backspaces, then type the
            // real workspace path. The Enter-confirmed result must reflect the
            // backspace edits.
            await PtyTuiTestHelpers
                .TypeStringAsync(
                    "wrong",
                    process);

            for (
                var i = 0;
                i < 5;
                i++)
            {
                await PtyTuiTestHelpers
                    .WriteKeyAsync(
                        0x7F, // DEL = backspace on most PTYs
                        process);

                await Task
                    .Delay(
                        PtyTuiTestHelpers.PerKeyDelay);
            }

            await PtyTuiTestHelpers
                .TypeStringAsync(
                    workspaceDir,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'\r',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    expectedSubstring: $"add-workspace {workspaceDir}",
                    normalizeVisibleText: true,
                    stdoutBuffer: stringBuilder,
                    tuiProcess: process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            var capturedOutput
                = stringBuilder
                    .ToString();

            Assert
                .Contains(
                    workspaceDir,
                    capturedOutput);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);

            PtyTuiTestHelpers
                .DeleteFakeWorkspace(
                    workspaceDir);
        }
    }

    [Fact]
    public async Task DaemonTui_PressA_EnterOnEmpty_ClosesModal_NoDaemonCall()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'a',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "Add workspace",
                    stringBuilder,
                    process);

            // Enter on empty input → silently closes modal, no daemon call.
            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'\r',
                    process);

            // Wait for the next poll-tick refresh so the modal is gone and any
            // (incorrect) add-workspace line would have been flushed by now.
            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            700));

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            Assert
                .DoesNotContain(
                    "add-workspace",
                    stringBuilder
                        .ToString());
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressA_Esc_ClosesModal_NoDaemonCall()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'a',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "Add workspace",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    0x1B,
                    process);

            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            700));

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            Assert
                .DoesNotContain(
                    "add-workspace",
                    stringBuilder
                        .ToString());
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressA_OpensAddModal_PressEscQ_Exits()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'a',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "Add workspace",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    0x1B,
                    process);

            // The modal close + main view refresh is driven by the next poll tick
            // (1 s) or the next keystroke. Give it a moment.
            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            500));

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms after 'q'. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            var capturedOutput
                = stringBuilder
                    .ToString();

            Assert
                .DoesNotContain(
                    "InvalidOperationException",
                    capturedOutput);

            Assert
                .DoesNotContain(
                    "Unhandled exception",
                    capturedOutput);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressA_Type_Enter_AddsWorkspace()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        var workspaceDir
            = PtyTuiTestHelpers.CreateFakeWorkspace();

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'a',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "Add workspace",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .TypeStringAsync(
                    workspaceDir,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'\r',
                    process);

            // The event log shows "add-workspace <path>". Status (ok / errored)
            // depends on whether the daemon can actually load the fake .sln —
            // we don't assert on status, only on the op showing up.
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    expectedSubstring: $"add-workspace {workspaceDir}",
                    normalizeVisibleText: true,
                    stdoutBuffer: stringBuilder,
                    tuiProcess: process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            Assert
                .Contains(
                    "add-workspace",
                    stringBuilder
                        .ToString());
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);

            PtyTuiTestHelpers
                .DeleteFakeWorkspace(
                    workspaceDir);
        }
    }

    [Fact]
    public async Task DaemonTui_PressEsc_Exits()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    0x1B,
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms after Esc. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressQ_Exits()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms after 'q'. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressQuestion_TogglesHelp()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            // Press '?' once → expanded help line appears.
            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'?',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "toggle help",
                    stringBuilder,
                    process);

            // Press '?' again → toggles off. We can't reliably detect the
            // re-collapsed state in scrollback (the new compact line is
            // identical to the boot-time one), so we only assert no crash.
            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'?',
                    process);

            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            300));

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }
}

/// <summary>
/// PTY tests that assume the daemon has zero warm sessions (so navigation
/// keys clamp at 0 and ops on no-selection log "skipped"). Lives in its own
/// class so xUnit hands it a *fresh* <see cref="DaemonFixture"/> instance
/// uncontaminated by the add-workspace tests in <see cref="DaemonTuiPtyTests"/>.
/// </summary>
[Collection("Pty")]
public sealed class DaemonTuiNoSessionsPtyTests
    : IClassFixture<DaemonFixture>
{
    private readonly DaemonFixture _daemonFixture;

    public DaemonTuiNoSessionsPtyTests(
        DaemonFixture daemonFixture)
    {
        _daemonFixture
            = daemonFixture;
    }

    [Fact]
    public async Task DaemonTui_PressD_NoSelection_LogsSkipped()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            // The fixture's daemon starts with no warm sessions, so the TUI's
            // selection is empty. Pressing 'd' must log a "skipped" remove-workspace.
            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'d',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "remove-workspace",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "skipped",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressJ_NoSessions_NoCrash()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "no warm sessions",
                    stringBuilder,
                    process);

            // With zero sessions, SelectDown() clamps to 0 — nothing renders
            // differently. We're checking that the input loop does not throw.
            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'j',
                    process);

            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            300));

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms after 'j' + 'q'. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            var capturedOutput
                = stringBuilder
                    .ToString();

            Assert
                .DoesNotContain(
                    "Unhandled exception",
                    capturedOutput);

            Assert
                .DoesNotContain(
                    "IndexOutOfRange",
                    capturedOutput);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressR_NoSelection_LogsSkipped()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'r',
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "reload",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "skipped",
                    stringBuilder,
                    process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }
}

/// <summary>
/// Companion to <see cref="DaemonTuiPtyTests"/> that force-kills the daemon
/// mid-session and asserts the TUI renders the DISCONNECTED banner. Lives in
/// its own class so xUnit hands it a *fresh* <see cref="DaemonFixture"/>
/// instance — sharing one with the main test class would leave the stale
/// socket file behind for subsequent tests and break auto-spawn detection.
/// </summary>
[Collection("Pty")]
public sealed class DaemonTuiDisconnectionPtyTests
    : IClassFixture<DaemonFixture>
{
    private readonly DaemonFixture _daemonFixture;

    public DaemonTuiDisconnectionPtyTests(
        DaemonFixture daemonFixture)
    {
        _daemonFixture
            = daemonFixture;
    }

    [Fact]
    public async Task DaemonTui_DaemonDiesMidSession_RendersDisconnected()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    _daemonFixture
                        .XdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    "csf daemon",
                    stringBuilder,
                    process);

            // Force-kill the daemon. The TUI's poll loop ticks every ~1s; the
            // next tick after the daemon dies will set Disconnected = true and
            // re-render the header as "DISCONNECTED, retrying…".
            _daemonFixture
                .KillDaemon();

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    expectedSubstring: "DISCONNECTED",
                    stdoutBuffer: stringBuilder,
                    tuiProcess: process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms after daemon kill + 'q'. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }
}

/// <summary>
/// Companion to <see cref="DaemonTuiPtyTests"/> that exercises the no-daemon-
/// running path. Does NOT use <see cref="DaemonFixture"/>: each test gets its
/// own <c>XDG_RUNTIME_DIR</c> so <c>DaemonAutoSpawn</c> finds no socket and
/// must spawn its own daemon. Same <c>[Collection("Pty")]</c> as the fixture-
/// based tests so all PTY tests run serially.
/// </summary>
[Collection("Pty")]
public sealed class DaemonTuiAutoSpawnPtyTests
{
    [Fact]
    public async Task DaemonTui_NoFixture_AutoSpawnsDaemon()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported())
        {
            return;
        }

        var xdgRuntimeDir
            = PtyTuiTestHelpers
                .CreateShortRuntimeDir(
                    "csf-tui-as");

        using var process
            = PtyTuiTestHelpers
                .StartTuiInPty(
                    xdgRuntimeDir);

        StringBuilder stringBuilder
            = new();

        try
        {
            // Auto-spawn has higher startup cost (daemon process + socket bind +
            // first ping) so allow 12s for the header to land.
            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    expectedSubstring: "csf daemon",
                    stdoutBuffer: stringBuilder,
                    tuiProcess: process);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            var exited
                = process
                    .WaitForExit(
                        PtyTuiTestHelpers.ReadDeadlineMs);

            await PtyTuiTestHelpers
                .DrainStdoutAsync(
                    stringBuilder,
                    process);

            Assert
                .True(
                    exited,
                    $"Auto-spawn TUI did not exit within {PtyTuiTestHelpers.ReadDeadlineMs}ms after 'q'. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);

            // The auto-spawned daemon is detached from the TUI, so killing the
            // TUI does not stop it. Find its PID via the socket directory and
            // best-effort kill it before removing the runtime dir.
            PtyTuiTestHelpers
                .KillDetachedDaemons(
                    xdgRuntimeDir);

            try
            {
                Directory
                    .Delete(
                        xdgRuntimeDir,
                        recursive: true);
            }
            catch
            {
                // Best-effort cleanup — orphans here cost a few KB of /tmp,
                // not a test failure.
            }
        }
    }
}

/// <summary>
/// Shared helpers for the PTY-based TUI integration tests. Encapsulates the
/// <c>script(1)</c> spawn dance, raw-byte writes to the PTY master, and
/// substring-based output polling. All members are static so both
/// <see cref="DaemonTuiPtyTests"/> and <see cref="DaemonTuiAutoSpawnPtyTests"/>
/// share one implementation.
/// </summary>
internal static class PtyTuiTestHelpers
{
    // A deadline, not a budget: a passing test returns as soon as the text lands, so a
    // long deadline costs nothing when the TUI is quick and only matters when it is slow.
    // 8 s failed on the CI runner under two concurrent runs (the header had not been
    // drawn: only the cursor-hide escape had arrived), so the deadline allows for a
    // loaded machine.
    public const int ReadDeadlineMs
        = 30000;

    private const string ScriptBinaryPath
        = "/usr/bin/script";

    // sun_path holds 108 bytes, the terminating NUL included.
    private const int SocketPathByteLimit
        = 107;

    public static readonly TimeSpan PerKeyDelay
        = TimeSpan
            .FromMilliseconds(
                30);

    // One reader per TUI process, started with it (StartTuiInPty): the terminal output is
    // drained from the first byte to the process's exit, whatever the test is doing in
    // between. Every test used to read only while it waited for a substring; once it had
    // sent `q` it waited for the exit without reading, the pipe from script(1) filled (the
    // final redraw and the alternate-screen exit are several KiB), script(1) blocked on its
    // write and never exited, and all 13 tests failed on "did not exit within 8000ms".
    private static readonly ConditionalWeakTable<Process, PtyOutput> Outputs
        = new();

    /// <summary>
    /// Creates a tempdir with a single empty <c>.sln</c> file so the daemon's
    /// <c>WorkspaceResolver.WalkUp</c> stops at this directory and accepts it
    /// as a workspace root for <c>op:add-workspace</c>. Caller must delete via
    /// <see cref="DeleteFakeWorkspace"/>.
    /// </summary>
    public static string CreateFakeWorkspace()
    {
        var workspaceDir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-tui-pty-ws-{Guid.NewGuid():N}");

        Directory
            .CreateDirectory(
                workspaceDir);

        File
            .WriteAllText(
                Path
                    .Combine(
                        workspaceDir,
                        "FakeWorkspace.sln"),
                "");

        return workspaceDir;
    }

    /// <summary>
    /// A fresh runtime directory for one daemon whose socket path,
    /// <c>&lt;dir&gt;/csf/global.sock</c>, fits a Unix socket address (107 bytes). The
    /// temp folder is tried first, then shorter well-known folders; when none fits, the
    /// test fails with the lengths, instead of every test failing on a bind error.
    /// </summary>
    public static string CreateShortRuntimeDir(
        string prefix)
    {
        var suffix
            = Guid
                .NewGuid()
                .ToString(
                    "N")[..8];

        string[] baseDirs =
        [
            Path.GetTempPath(),
            "/dev/shm",
            "/tmp",
        ];

        List<string> tooLong
            = new();

        foreach (var baseDir in baseDirs
            .Select(
                Path.GetFullPath)
            .Distinct())
        {
            if (!Directory
                .Exists(
                    baseDir))
            {
                continue;
            }

            var runtimeDir
                = Path
                    .Combine(
                        baseDir,
                        $"{prefix}-{suffix}");

            var socketPathBytes
                = Encoding
                    .UTF8
                    .GetByteCount(
                        Path
                            .Combine(
                                runtimeDir,
                                "csf",
                                "global.sock"));

            if (socketPathBytes > SocketPathByteLimit)
            {
                tooLong
                    .Add(
                        $"{runtimeDir} ({socketPathBytes} bytes)");

                continue;
            }

            Directory
                .CreateDirectory(
                    runtimeDir);

            return runtimeDir;
        }

        throw new InvalidOperationException(
            $"No folder gives the daemon a socket path within {SocketPathByteLimit} bytes: "
                + string
                    .Join(
                        ", ",
                        tooLong)
                + ". Point TMPDIR at a shorter folder.");
    }

    public static void DeleteFakeWorkspace(
        string workspaceDir)
    {
        try
        {
            Directory
                .Delete(
                    workspaceDir,
                    recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    /// <summary>
    /// Copies everything the terminal produced into <paramref name="stdoutBuffer"/>, waiting
    /// at most <see cref="ReadDeadlineMs"/> for the output to end (the process's exit closes
    /// the pipe). Bounded: a process that never exits does not hang the test here.
    /// </summary>
    public static async Task DrainStdoutAsync(
        StringBuilder stdoutBuffer,
        Process tuiProcess)
    {
        var ptyOutput
            = OutputOf(
                tuiProcess);

        try
        {
            await ptyOutput
                .Completed
                .WaitAsync(
                    TimeSpan
                        .FromMilliseconds(
                            ReadDeadlineMs));
        }
        catch (TimeoutException)
        {
            // The process is still writing; what has arrived so far is copied.
        }

        ptyOutput
            .CopyNewTo(
                stdoutBuffer);
    }

    /// <summary>
    /// Belt-and-braces process cleanup. The <c>using var</c> on the Process
    /// disposes the handle but does not guarantee the underlying script(1)
    /// and csf children are dead. Called from every test's <c>finally</c>.
    /// </summary>
    public static void EnsureProcessExited(
        Process tuiProcess)
    {
        try
        {
            if (tuiProcess
                .HasExited)
            {
                return;
            }

            tuiProcess
                .Kill(
                    entireProcessTree: true);

            tuiProcess
                .WaitForExit(
                    2000);
        }
        catch
        {
            // Best-effort.
        }
    }

    /// <summary>
    /// True when the host can run PTY tests: Linux with <c>script(1)</c>. Another
    /// platform returns false and the tests return early (they are Linux-only by design).
    /// Linux WITHOUT script(1) throws, so the suite fails and says why: returning false
    /// there made all 13 tests pass without running anything.
    /// </summary>
    public static bool IsPtyHostSupported()
    {
        if (!RuntimeInformation
            .IsOSPlatform(
                OSPlatform.Linux))
        {
            return false;
        }

        if (!File
            .Exists(
                ScriptBinaryPath))
        {
            throw new InvalidOperationException(
                $"The PtyTests need script(1) at {ScriptBinaryPath} (package util-linux or bsdutils). "
                    + """Install it, or exclude the PtyTests explicitly with --filter "FullyQualifiedName!~PtyTests".""");
        }

        return true;
    }

    /// <summary>
    /// Best-effort cleanup for auto-spawned daemons. Walks <c>$XDG_RUNTIME_DIR/csf</c>
    /// looking for pid files; if none exist, falls back to <c>pgrep -f</c> on the
    /// runtime dir path so a daemon binding the exact socket is identified. Failing
    /// silently is acceptable here — orphans are small and short-lived.
    /// </summary>
    public static void KillDetachedDaemons(
        string xdgRuntimeDir)
    {
        try
        {
            using var process
                = Process
                    .Start(
                        new ProcessStartInfo(
                            "pgrep",
                            $"-f \"csf daemon\"")
                        {
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            UseShellExecute = false,
                        });

            if (process is null)
            {
                return;
            }

            var pgrepOutput
                = process
                    .StandardOutput
                    .ReadToEnd();

            process
                .WaitForExit(
                    1000);

            foreach (var pidLine in pgrepOutput
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int
                    .TryParse(
                        pidLine
                            .Trim(),
                        out var pid))
                {
                    continue;
                }

                TryKillIfRuntimeDirMatches(
                    pid,
                    xdgRuntimeDir);
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    private static void TryKillIfRuntimeDirMatches(
        int pid,
        string xdgRuntimeDir)
    {
        try
        {
            // Read /proc/<pid>/environ to confirm this csf daemon belongs to our
            // test's XDG_RUNTIME_DIR before we kill it. Avoids stomping on a
            // user's real daemon if they happen to be running one.
            var environPath
                = $"/proc/{pid}/environ";

            if (!File
                .Exists(
                    environPath))
            {
                return;
            }

            var environContent
                = File
                    .ReadAllText(
                        environPath);

            if (!environContent
                .Contains(
                    $"XDG_RUNTIME_DIR={xdgRuntimeDir}"))
            {
                return;
            }

            using var process
                = Process
                    .GetProcessById(
                        pid);

            process
                .Kill(
                    entireProcessTree: true);

            process
                .WaitForExit(
                    2000);
        }
        catch
        {
            // Best-effort.
        }
    }

    // The TUI draws inside Spectre panels that word-wrap long rows and frame
    // them with box-drawing borders, so a single logical string (e.g.
    // "add-workspace <path>") is split across lines by a │ border, padding, and
    // a newline. Collapse the raw terminal bytes to their visible text — ANSI
    // escapes stripped, vertical borders dropped, whitespace runs squeezed to a
    // single space — so substring assertions survive panel wrapping at any
    // terminal width.
    public static string NormalizeVisibleText(
        string raw)
    {
        var withoutAnsi
            = Regex
                .Replace(
                    raw,
                    "\x1b(\\[[0-9;?]*[A-Za-z]|[=>])",
                    "");

        var withoutBorders
            = withoutAnsi
                .Replace(
                    '│',
                    ' ');

        return Regex
            .Replace(
                withoutBorders,
                "\\s+",
                " ");
    }

    /// <summary>
    /// Spawns <c>script(1) -q -e -f -c "csf tui" /dev/null</c> with
    /// <paramref name="xdgRuntimeDir"/> injected so the TUI talks to the right
    /// socket, and starts the reader that drains its terminal output until it exits.
    /// The <c>-f</c> flush flag is critical for our line-by-line PTY reads.
    /// </summary>
    public static Process StartTuiInPty(
        string xdgRuntimeDir,
        string arguments = "tui")
    {
        var csfPath
            = CsfBinaryPath.Resolve();

        ProcessStartInfo processStartInfo
            = new(
                ScriptBinaryPath)
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        processStartInfo
            .ArgumentList
            .Add(
                "-q"); // suppress script's own banner

        processStartInfo
            .ArgumentList
            .Add(
                "-e"); // propagate child exit code

        processStartInfo
            .ArgumentList
            .Add(
                "-f"); // flush after each write — critical for our PTY reads

        processStartInfo
            .ArgumentList
            .Add(
                "-c");

        processStartInfo
            .ArgumentList
            .Add(
                $"{csfPath} {arguments}");

        processStartInfo
            .ArgumentList
            .Add(
                "/dev/null"); // typescript output discarded

        processStartInfo
            .EnvironmentVariables["XDG_RUNTIME_DIR"]
            = xdgRuntimeDir;

        var process
            = Process
                .Start(
                    processStartInfo)
                ?? throw new InvalidOperationException(
                    "Failed to start TUI process via script(1)");

        Outputs
            .Add(
                process,
                new PtyOutput(
                    process));

        return process;
    }

    /// <summary>
    /// Types a string into the TUI one character at a time, with a small delay
    /// between bytes so Spectre's <c>Console.ReadKey</c> input loop drains each
    /// byte before the next arrives. Bursty PTY writes can collapse adjacent
    /// keystrokes on slower hosts.
    /// </summary>
    public static async Task TypeStringAsync(
        string text,
        Process tuiProcess)
    {
        foreach (var character in text)
        {
            await WriteKeyAsync(
                (byte)character,
                tuiProcess);

            await Task
                .Delay(
                    PerKeyDelay);
        }
    }

    /// <summary>
    /// Waits until <paramref name="expectedSubstring"/> has appeared in the terminal
    /// output, copying everything that arrives into <paramref name="stdoutBuffer"/> on
    /// the way. Fails when the TUI exits first, or at the deadline.
    /// </summary>
    public static async Task WaitForOutputAsync(
        string expectedSubstring,
        StringBuilder stdoutBuffer,
        Process tuiProcess,
        int? deadlineMs = null,
        int fromIndex = 0,
        bool normalizeVisibleText = false)
    {
        var effectiveDeadlineMs
            = deadlineMs
                ?? ReadDeadlineMs;

        var deadline
            = DateTime
                .UtcNow
                .AddMilliseconds(
                    effectiveDeadlineMs);

        var ptyOutput
            = OutputOf(
                tuiProcess);

        while (true)
        {
            var outputEnded
                = ptyOutput
                    .Completed
                    .IsCompleted;

            ptyOutput
                .CopyNewTo(
                    stdoutBuffer);

            // fromIndex: only output after that point counts (a second look for text that was
            // on the first screen too).
            var captured
                = stdoutBuffer.Length > fromIndex
                    ? stdoutBuffer
                        .ToString(
                            fromIndex,
                            stdoutBuffer.Length - fromIndex)
                    : "";

            var haystack
                = normalizeVisibleText
                    ? NormalizeVisibleText(
                        captured)
                    : captured;

            if (haystack
                .Contains(
                    expectedSubstring))
            {
                return;
            }

            if (outputEnded)
            {
                tuiProcess
                    .WaitForExit(
                        1000);

                throw new InvalidOperationException(
                    $"TUI exited (code {(tuiProcess.HasExited ? tuiProcess.ExitCode : -1)}) before '{expectedSubstring}' appeared. "
                        + $"Captured: {stdoutBuffer}");
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new InvalidOperationException(
                    $"Did not observe '{expectedSubstring}' in TUI output within {effectiveDeadlineMs}ms. "
                        + $"Captured: {stdoutBuffer}");
            }

            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            25));
        }
    }

    private static PtyOutput OutputOf(
        Process tuiProcess)
        => Outputs
            .TryGetValue(
                tuiProcess,
                out var ptyOutput)
            ? ptyOutput
            : throw new InvalidOperationException(
                "The process was not started by StartTuiInPty.");

    /// <summary>
    /// Writes several bytes in one write, as a terminal delivers keys pressed together
    /// (an escape sequence, or Escape followed at once by a letter).
    /// </summary>
    public static async Task WriteBytesAsync(
        byte[] bytes,
        Process tuiProcess)
    {
        await tuiProcess
            .StandardInput
            .BaseStream
            .WriteAsync(
                bytes);

        await tuiProcess
            .StandardInput
            .BaseStream
            .FlushAsync();
    }

    public static async Task WriteKeyAsync(
        byte keyByte,
        Process tuiProcess)
    {
        // Write a single raw byte to script(1)'s stdin. We bypass the
        // StreamWriter wrapper (which line-buffers) and write to the
        // underlying BaseStream so the byte flushes immediately — script
        // proxies stdin to the PTY slave one byte at a time.
        await tuiProcess
            .StandardInput
            .BaseStream
            .WriteAsync(
                new[]
                {
                    keyByte
                }
                    .AsMemory(
                        0,
                        1));

        await tuiProcess
            .StandardInput
            .BaseStream
            .FlushAsync();
    }

    // The terminal output of one TUI process, read by a task of its own from start to exit.
    // stderr is read too, so neither pipe can fill. The copy to a test's own buffer is
    // incremental: a test sees every byte exactly once, in order.
    private sealed class PtyOutput
    {
        private readonly StringBuilder _all
            = new();

        private int _copied;

        private readonly object _lock
            = new();

        public PtyOutput(
            Process process)
        {
            Completed
                = Task
                    .Run(
                        () => ReadToEndAsync(
                            process
                                .StandardOutput));

            _
                = Task
                    .Run(
                        () => process
                            .StandardError
                            .ReadToEndAsync());
        }

        public Task Completed { get; }

        public void CopyNewTo(
            StringBuilder target)
        {
            lock (_lock)
            {
                if (_all.Length > _copied)
                {
                    target
                        .Append(
                            _all,
                            _copied,
                            _all.Length - _copied);

                    _copied
                        = _all
                            .Length;
                }
            }
        }

        private async Task ReadToEndAsync(
            StreamReader reader)
        {
            var buffer
                = new char[4096];

            while (true)
            {
                int read;

                try
                {
                    read
                        = await reader
                            .ReadAsync(
                                buffer,
                                0,
                                buffer
                                    .Length);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (read <= 0)
                {
                    return;
                }

                lock (_lock)
                {
                    _all
                        .Append(
                            buffer,
                            0,
                            read);
                }
            }
        }
    }
}
