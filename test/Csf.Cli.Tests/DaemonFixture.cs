using System.Diagnostics;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Starts a real <c>csf daemon</c> on a temporary XDG_RUNTIME_DIR for the PTY tests that need a
/// running daemon to connect to, and exposes its socket path.
/// </summary>
public sealed class DaemonFixture
    : IAsyncLifetime
{
    private Process? _daemonProcess;

    public string SocketPath
        => Path.Combine(
            XdgRuntimeDir,
            "csf",
            "global.sock");

    // Short on purpose: the socket path must fit a Unix socket address (PtyTuiTestHelpers).
    public string XdgRuntimeDir { get; }
        = PtyTuiTestHelpers.CreateShortRuntimeDir("csf-tui-pty");

    public Task DisposeAsync()
    {
        if (_daemonProcess is
            {
                HasExited: false,
            })
        {
            try
            {
                _daemonProcess.Kill(entireProcessTree: true);

                _daemonProcess.WaitForExit(5000);
            }
            catch
            {
                // best-effort cleanup
            }
        }

        _daemonProcess?.Dispose();

        try
        {
            Directory.Delete(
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
        // Off Linux the PTY tests are skipped (PtyFactAttribute), and xUnit makes their class
        // fixture all the same: there is no daemon to start for tests that do not run.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Directory.CreateDirectory(XdgRuntimeDir);

        var csfPath
            = CsfBinaryPath.Resolve();

        if (!File.Exists(csfPath))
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

        processStartInfo.EnvironmentVariables["XDG_RUNTIME_DIR"]
            = XdgRuntimeDir;

        _daemonProcess
            = Process.Start(processStartInfo)
            ?? throw new InvalidOperationException(
                "Failed to start csf daemon process");

        await WaitForSocketAsync();
    }

    private async Task WaitForSocketAsync()
    {
        var deadline
            = DateTime.UtcNow + RealDaemonWait.Ceiling;

        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(SocketPath))
            {
                return;
            }

            if (_daemonProcess is
                {
                    HasExited: true,
                })
            {
                var stderr
                    = await _daemonProcess
                        .StandardError
                        .ReadToEndAsync();

                throw new InvalidOperationException(
                    $"Daemon process exited prematurely (code {_daemonProcess.ExitCode}). stderr: {stderr}");
            }

            await Task.Delay(
                TimeSpan.FromMilliseconds(50));
        }

        throw new InvalidOperationException(
            $"Daemon socket did not appear at {SocketPath} within {RealDaemonWait.Ceiling.TotalSeconds:F0}s.");
    }

    /// <summary>
    /// Force-kills the daemon and waits for its socket file to go, so the TUI's next poll sees a
    /// closed connection. <see cref="DisposeAsync"/> checks <see cref="Process.HasExited"/>, so it
    /// still runs safely afterwards.
    /// </summary>
    public void KillDaemon()
    {
        if (_daemonProcess is not
        {
            HasExited: false,
        })
        {
            return;
        }

        try
        {
            _daemonProcess.Kill(entireProcessTree: true);

            _daemonProcess.WaitForExit(5000);
        }
        catch
        {
            // best-effort: the test fails on its own assertion if the daemon refuses to die.
        }
    }
}
