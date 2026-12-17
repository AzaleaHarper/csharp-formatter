using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// PTY-driven checks of the TUI's behaviour at the terminal: how fast `q` quits, Escape
/// and `q` pressed together, and the window changing size (the pseudo-terminal is resized
/// with TIOCSWINSZ, which the kernel turns into SIGWINCH for the TUI).
/// </summary>
[Collection("Pty")]
public sealed class DaemonTuiBehaviourPtyTests
    : IClassFixture<DaemonFixture>
{
    private readonly DaemonFixture _daemonFixture;

    public DaemonTuiBehaviourPtyTests(
        DaemonFixture daemonFixture)
    {
        _daemonFixture
            = daemonFixture;
    }

    [Fact]
    public async Task DaemonTui_EscapeAndQTogether_InTheAddDialog_Quit()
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

            // Both bytes in one write, as a terminal delivers the two keys pressed together;
            // the console reads them as Alt+q. The dialog used to take the `q` as text.
            await PtyTuiTestHelpers
                .WriteBytesAsync(
                    [
                        0x1B,
                        (byte)'q'
                    ],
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
                    $"TUI did not exit on Escape+q. Captured stdout: {stringBuilder}");

            Assert
                .Equal(
                    0,
                    process
                        .ExitCode);

            Assert
                .DoesNotContain(
                    "add-workspace",
                    PtyTuiTestHelpers
                        .NormalizeVisibleText(
                            stringBuilder
                                .ToString()));
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    [Fact]
    public async Task DaemonTui_PressQ_ExitsWithinASecond()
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
                    $"TUI did not exit. Captured stdout: {stringBuilder}");

            // The poll loop's tick used to be waited for (1 s tick plus a 2 s grace: 2.1 s).
            // A wall-clock budget cannot tell that apart from a loaded machine, so the
            // mechanism is asserted instead: quitting says when the poll loop did not stop.
            Assert
                .DoesNotContain(
                    DaemonTuiCommand.PollLoopDidNotStopMessage,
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
    public async Task DaemonTui_WindowShrinksBelowTheMinimum_SaysWhatItNeeds_AndRecoversWhenItGrows()
    {
        if (!PtyTuiTestHelpers.IsPtyHostSupported()
            || !File
                .Exists(
                    "/usr/bin/python3"))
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
                    "Workspace",
                    stringBuilder,
                    process);

            ResizeTerminal(
                columns: 80,
                rows: 8,
                scriptProcess: process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    expectedSubstring: "the terminal has 8 rows, 11 are needed",
                    normalizeVisibleText: true,
                    stdoutBuffer: stringBuilder,
                    tuiProcess: process);

            // The first screen stays in the capture, so the table's return is looked for in
            // the output after the notice only.
            var afterTheNotice
                = stringBuilder
                    .Length;

            ResizeTerminal(
                columns: 80,
                rows: 30,
                scriptProcess: process);

            await PtyTuiTestHelpers
                .WaitForOutputAsync(
                    expectedSubstring: "(no warm sessions)",
                    fromIndex: afterTheNotice,
                    stdoutBuffer: stringBuilder,
                    tuiProcess: process);

            var redrawn
                = PtyTuiTestHelpers
                    .NormalizeVisibleText(
                        stringBuilder
                            .ToString()[^Math.Min(stringBuilder.Length, 4000)..]);

            Assert
                .Contains(
                    "Workspace",
                    redrawn);

            await PtyTuiTestHelpers
                .WriteKeyAsync(
                    (byte)'q',
                    process);

            Assert
                .True(
                    process
                        .WaitForExit(
                            PtyTuiTestHelpers.ReadDeadlineMs),
                    $"TUI did not exit after the resizes. Captured stdout: {stringBuilder}");
        }
        finally
        {
            PtyTuiTestHelpers
                .EnsureProcessExited(
                    process);
        }
    }

    // Sets the pseudo-terminal's size through the TUI's own stdin (the pty slave), as a
    // terminal emulator does when its window changes.
    private static void ResizeTerminal(
        int columns,
        int rows,
        Process scriptProcess)
    {
        var tuiPid
            = ChildPidOf(
                scriptProcess
                    .Id);

        using var python
            = Process
                .Start(
                    new ProcessStartInfo(
                        "/usr/bin/python3")
                    {
                        ArgumentList
                            =
                            {
                                "-c",
                                "import fcntl, os, struct, sys, termios\n"
                                    + "fd = os.open(sys.argv[1], "
                                    + "os.O_RDWR | os.O_NOCTTY)\n"
                                    + "fcntl.ioctl(fd, termios.TIOCSWINSZ, "
                                    + "struct.pack('HHHH', int(sys.argv[2]), "
                                    + "int(sys.argv[3]), 0, 0))\n",
                                $"/proc/{tuiPid}/fd/0",
                                rows
                                    .ToString(
                                        CultureInfo.InvariantCulture),
                                columns
                                    .ToString(
                                        CultureInfo.InvariantCulture),
                            },
                        RedirectStandardError = true,
                        UseShellExecute = false,
                    })
                ?? throw new InvalidOperationException(
                    "python3 did not start");

        var stderr
            = python
                .StandardError
                .ReadToEnd();

        python
            .WaitForExit(
                5000);

        Assert
            .True(
                python.ExitCode == 0,
                $"the resize failed: {stderr}");
    }

    // script(1)'s child is the TUI (the shell it runs the command through, or csf itself).
    private static int ChildPidOf(
        int parentPid)
    {
        for (
            var attempt = 0;
            attempt < 50;
            attempt++)
        {
            foreach (var procDir in Directory
                .EnumerateDirectories(
                    "/proc"))
            {
                if (!int
                    .TryParse(
                        Path
                            .GetFileName(
                                procDir),
                        out var pid))
                {
                    continue;
                }

                try
                {
                    var stat
                        = File
                            .ReadAllText(
                                Path
                                    .Combine(
                                        procDir,
                                        "stat"));

                    var afterName
                        = stat[(stat.LastIndexOf(')') + 2)..]
                            .Split(
                                ' ');

                    if (int
                        .Parse(
                            afterName[1],
                            CultureInfo.InvariantCulture)
                        == parentPid)
                    {
                        return pid;
                    }
                }
                catch (IOException)
                {
                    // The process went away.
                }
            }

            Thread
                .Sleep(
                    100);
        }

        throw new InvalidOperationException(
            $"no child of process {parentPid} was found");
    }
}
