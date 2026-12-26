using System.Diagnostics;
using Csf.Daemon;

namespace Csf.Cli.Tests;

/// <summary>
/// The csf daemon processes of one test: those whose environment names the test's own
/// runtime folder (<c>XDG_RUNTIME_DIR</c>), read from <c>/proc</c>. A test that starts
/// daemons counts them this way and kills what it counted, by pid. Windows does not show
/// another process's environment: there it is the one process the pid file of the folder's
/// endpoint names, while it runs, so a second daemon on that endpoint is not seen.
/// </summary>
internal static class DaemonProcesses
{
    public static void Kill(
        IEnumerable<int> pids)
    {
        foreach (var pid in pids)
        {
            try
            {
                using var process
                    = Process.GetProcessById(pid);

                process.Kill();
            }
            catch (ArgumentException)
            {
                // Already gone.
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }
    }

    public static async Task<IReadOnlyList<int>> WaitUntilGoneAsync(
        string runtimeDirectory,
        TimeSpan timeout)
    {
        var deadline
            = DateTime.UtcNow + timeout;

        while (true)
        {
            var pids
                = WithRuntimeDirectory(runtimeDirectory);

            if (pids.Count == 0
                || DateTime.UtcNow >= deadline)
            {
                return pids;
            }

            await Task.Delay(100);
        }
    }

    public static IReadOnlyList<int> WithRuntimeDirectory(
        string runtimeDirectory)
    {
        if (OperatingSystem.IsWindows())
        {
            return DaemonPidFile.Read(
                RuntimeEndpoint.Of(runtimeDirectory)) is { } recorded
                && IsRunning(recorded)
                ? [
                    recorded,
                ]
                : [];
        }

        List<int> pids
            = new();

        foreach (var processDirectory in Directory.EnumerateDirectories(
            "/proc"))
        {
            if (!int.TryParse(
                Path.GetFileName(processDirectory),
                out var pid))
            {
                continue;
            }

            try
            {
                var commandLine
                    = File.ReadAllText(
                        Path.Combine(
                            processDirectory,
                            "cmdline"))
                        .Replace(
                            '\0',
                            ' ');

                if (!commandLine.Contains(
                    " daemon",
                    StringComparison.Ordinal)
                    || !commandLine.Contains(
                        "csf",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                var environment
                    = File.ReadAllText(
                        Path.Combine(
                            processDirectory,
                            "environ"))
                        .Split('\0');

                if (environment.Contains(
                    $"XDG_RUNTIME_DIR={runtimeDirectory}",
                    StringComparer.Ordinal))
                {
                    pids.Add(pid);
                }
            }
            catch (IOException)
            {
                // The process ended while it was being read.
            }
            catch (UnauthorizedAccessException)
            {
                // Another user's process.
            }
        }

        return pids;
    }

    private static bool IsRunning(
        int pid)
    {
        try
        {
            using var process
                = Process.GetProcessById(pid);

            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
