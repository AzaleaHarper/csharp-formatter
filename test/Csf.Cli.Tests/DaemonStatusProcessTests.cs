using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf daemon --status</c> starts no daemon, and a csf run as <c>dotnet csf.dll</c> starts
/// one that works. Before, <c>--status</c> with no daemon started one and printed its empty
/// table, and <c>dotnet csf.dll</c> spawned the bare dotnet host with <c>daemon</c> as its
/// argument, waited ten seconds for a socket that never came and fell back to in-process.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonStatusProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-status-")
            .FullName;

    public DaemonStatusProcessTests()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        Directory
            .CreateDirectory(
                Work);
    }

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

    [Fact]
    public async Task A_Run_As_Dotnet_Csf_Dll_Starts_A_Working_Daemon()
    {
        var file
            = Path
                .Combine(
                    Work,
                    "F.cs");

        File
            .WriteAllText(
                file,
                "namespace N;\n\npublic class C\n{\n    public int X{get;set;}\n}\n");

        var run
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "--check",
                        file
                    ],
                    RuntimeDirectory,
                    command: [
                        DotnetHost.Resolve(),
                        CsfBinaryPath.Resolve() + ".dll"
                    ]);

        Assert
            .True(
                run.ExitCode == 1,
                run
                    .ToString());

        Assert
            .DoesNotContain(
                "daemon unavailable",
                run
                    .StandardError,
                StringComparison.Ordinal);

        var daemons
            = DaemonProcesses
                .WithRuntimeDirectory(
                    RuntimeDirectory);

        Assert
            .True(
                daemons.Count == 1,
                $"{daemons.Count} daemons: {string.Join(", ", daemons)}");

        var commandLine
            = File
                .ReadAllText(
                    $"/proc/{daemons[0]}/cmdline")
                .Replace(
                    '\0',
                    ' ');

        Assert
            .Contains(
                "csf.dll daemon",
                commandLine,
                StringComparison.Ordinal);

        var stop
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                stop.ExitCode == 0,
                stop
                    .ToString());

        Assert
            .Empty(
                await DaemonProcesses
                    .WaitUntilGoneAsync(
                        RuntimeDirectory,
                        TimeSpan
                            .FromSeconds(
                                10)));
    }

    public void Dispose()
    {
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

    [Fact]
    public async Task Status_With_No_Daemon_Says_So_And_Starts_None()
    {
        var status
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "daemon",
                        "--status"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                status.ExitCode == 0,
                status
                    .ToString());

        Assert
            .Contains(
                "csf daemon: no daemon running",
                status
                    .StandardError,
                StringComparison.Ordinal);

        var json
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "daemon",
                        "--status",
                        "--json"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                json.ExitCode == 0,
                json
                    .ToString());

        Assert
            .Contains(
                "\"sessions\":[]",
                json
                    .StandardOutput,
                StringComparison.Ordinal);

        Assert
            .Empty(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }
}
