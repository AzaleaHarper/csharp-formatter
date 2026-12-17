using System.Diagnostics;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// xUnit fixture that starts a real <c>csf daemon</c> (no --tui) on a temp
/// XDG_RUNTIME_DIR and exposes the socket path for tests that need a
/// running daemon to connect to. Used by the PTY integration tests.
/// </summary>
public sealed class DaemonFixture
    : IAsyncLifetime
{
    private Process? _daemonProcess;

    public string SocketPath
        => Path
            .Combine(
                XdgRuntimeDir,
                "csf",
                "global.sock");

    // Short on purpose: the socket path must fit a Unix socket address (PtyTuiTestHelpers).
    public string XdgRuntimeDir { get; }
        = PtyTuiTestHelpers
            .CreateShortRuntimeDir(
                "csf-tui-pty");

    public Task DisposeAsync()
    {
        if (_daemonProcess is
            {
                HasExited: false
            })
        {
            try
            {
                _daemonProcess
                    .Kill(
                        entireProcessTree: true);

                _daemonProcess
                    .WaitForExit(
                        5000);
            }
            catch
            {
                // best-effort cleanup
            }
        }

        _daemonProcess
            ?.Dispose();

        try
        {
            Directory
                .Delete(
                    XdgRuntimeDir,
                    recursive: true);
        }
        catch
        {
            // best-effort cleanup
        }

        return Task.CompletedTask;
    }

    public async Task InitializeAsync()
    {
        Directory
            .CreateDirectory(
                XdgRuntimeDir);

        var csfPath
            = CsfBinaryPath.Resolve();

        if (!File
            .Exists(
                csfPath))
        {
            throw new InvalidOperationException(
                $"csf binary not found at {csfPath}. Build src/Csf.Cli before running PTY tests.");
        }

        ProcessStartInfo processStartInfo
            = new(
                csfPath,
                "daemon")
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        processStartInfo
            .EnvironmentVariables["XDG_RUNTIME_DIR"]
            = XdgRuntimeDir;

        _daemonProcess
            = Process
                .Start(
                    processStartInfo)
                ?? throw new InvalidOperationException(
                    "Failed to start csf daemon process");

        await WaitForSocketAsync();
    }

    private async Task WaitForSocketAsync()
    {
        var deadline
            = DateTime
                .UtcNow
                .AddSeconds(
                    10);

        while (DateTime.UtcNow < deadline)
        {
            if (File
                .Exists(
                    SocketPath))
            {
                return;
            }

            if (_daemonProcess is
                {
                    HasExited: true
                })
            {
                var stderr
                    = await _daemonProcess
                        .StandardError
                        .ReadToEndAsync();

                throw new InvalidOperationException(
                    $"Daemon process exited prematurely (code {_daemonProcess
                        .ExitCode}). stderr: {stderr}");
            }

            await Task
                .Delay(
                    TimeSpan
                        .FromMilliseconds(
                            50));
        }

        throw new InvalidOperationException(
            $"Daemon socket did not appear at {SocketPath} within 10s.");
    }

    /// <summary>
    /// Mid-test seam used by the "daemon dies → DISCONNECTED banner" PTY test.
    /// Force-kills the daemon process and waits for the socket file to vanish
    /// so the TUI's next poll observes a closed connection. <see cref="DisposeAsync"/>
    /// is already idempotent (it checks <see cref="Process.HasExited"/>) so calling
    /// this from a test then letting Dispose run is safe.
    /// </summary>
    public void KillDaemon()
    {
        if (_daemonProcess is not
            {
                HasExited: false
            })
        {
            return;
        }

        try
        {
            _daemonProcess
                .Kill(
                    entireProcessTree: true);

            _daemonProcess
                .WaitForExit(
                    5000);
        }
        catch
        {
            // best-effort — the test will fail on its own assertion if the
            // daemon refuses to die.
        }
    }
}
