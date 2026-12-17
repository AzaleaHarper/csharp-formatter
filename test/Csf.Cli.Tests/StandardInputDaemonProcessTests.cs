using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf --stdin</c> through the daemon, in processes: the text travels in the request, the
/// formatted text comes back on the client's stdout as the in-process run writes it, and
/// the second run is served by the daemon the first started.
/// </summary>
[Collection("DaemonParity")]
public sealed class StandardInputDaemonProcessTests
    : IAsyncLifetime
{
    private const string UnformattedSource
        = "public class C{public void M(){}}";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-stdin-daemon-")
            .FullName;

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);
        }
        catch (TimeoutException)
        {
        }

        DaemonProcesses
            .Kill(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    public Task InitializeAsync()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        Directory
            .CreateDirectory(
                Work);

        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_Daemon_Formats_Standard_Input_As_The_In_Process_Run_Does()
    {
        var inProcess
            = await RunAsync(
                "--no-daemon",
                "--stdin",
                "C.cs");

        var cold
            = await RunAsync(
                "--stdin",
                "C.cs");

        var warm
            = await RunAsync(
                "--stdin",
                "C.cs");

        var check
            = await RunAsync(
                "--check",
                "--stdin",
                "C.cs");

        Assert
            .True(
                inProcess.ExitCode == 0,
                inProcess
                    .ToString());

        foreach (var run in new[]
            {
                cold,
                warm,
            })
        {
            Assert
                .True(
                    run.ExitCode == 0,
                    run
                        .ToString());

            Assert
                .Equal(
                    inProcess
                        .StandardOutput,
                    run
                        .StandardOutput);

            Assert
                .DoesNotContain(
                    "daemon unavailable",
                    run
                        .StandardError,
                    StringComparison.Ordinal);
        }

        Assert
            .True(
                check.ExitCode == 1,
                check
                    .ToString());

        Assert
            .Equal(
                "",
                $"{check.StandardOutput}{check.StandardError}");

        Assert
            .Single(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }

    private Task<CsfRun> RunAsync(
        params string[] arguments)
        => CsfProcess
            .RunAsync(
                Work,
                arguments,
                RuntimeDirectory,
                standardInput: UnformattedSource);
}
