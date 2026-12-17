using System.Diagnostics;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf tui</c> run as a process without a terminal. It used to spawn a daemon and then
/// abort (SIGABRT, exit 134) in Console.ReadKey; with stdout redirected it wrote the whole
/// screen's escape codes into the pipe and exited 0.
/// </summary>
public sealed class DaemonTuiProcessTests
{
    [Fact]
    public async Task Tui_WithoutATerminal_ExitsTwoWithAMessage_AndSpawnsNoDaemon()
    {
        var xdgRuntimeDir
            = PtyTuiTestHelpers
                .CreateShortRuntimeDir(
                    "csf-tui-nt");

        try
        {
            ProcessStartInfo processStartInfo
                = new(
                    CsfBinaryPath.Resolve(),
                    "tui")
                {
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                };

            processStartInfo
                .EnvironmentVariables["XDG_RUNTIME_DIR"]
                = xdgRuntimeDir;

            using var process
                = Process
                    .Start(
                        processStartInfo)
                    ?? throw new InvalidOperationException(
                        "csf did not start");

            process
                .StandardInput
                .Close();

            var stdout
                = process
                    .StandardOutput
                    .ReadToEndAsync();

            var stderr
                = process
                    .StandardError
                    .ReadToEndAsync();

            var exited
                = process
                    .WaitForExit(
                        15000);

            Assert
                .True(
                    exited,
                    "csf tui did not exit without a terminal");

            Assert
                .Equal(
                    2,
                    process
                        .ExitCode);

            Assert
                .Contains(
                    "interactive terminal",
                    await stderr);

            Assert
                .Equal(
                    "",
                    await stdout);

            // Nothing was spawned: no socket appears, now or a moment later.
            await Task
                .Delay(
                    1000);

            Assert
                .False(
                    File
                        .Exists(
                            Path
                                .Combine(
                                    xdgRuntimeDir,
                                    "csf",
                                    "global.sock")),
                    "a daemon was spawned before the terminal check");
        }
        finally
        {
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
                // Best-effort cleanup.
            }
        }
    }
}
