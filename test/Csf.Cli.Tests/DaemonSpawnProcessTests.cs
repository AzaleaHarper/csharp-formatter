using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon's first use, in processes: what <c>csf &lt;file&gt;</c> does when no daemon is
/// running yet, with one client and with many at once.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonSpawnProcessTests
    : IAsyncLifetime
{
    private readonly string _root
        = Directory.CreateTempSubdirectory(
            "csf-spawn-")
            .FullName;

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string Work
        => Path.Combine(
            _root,
            "work");

    // A daemon that died (kill -9) leaves its socket file behind. A client that took the file for
    // a listening daemon would fail its one ping and fall back in-process; the connect must be
    // refused instead, the spawned daemon unlink the dead file under the bind lock, and the run
    // go through it.
    [Fact]
    public async Task A_Socket_File_Nobody_Answers_On_Is_Replaced_By_A_Fresh_Daemon()
    {
        var socketDirectory
            = Path.Combine(
                RuntimeDirectory,
                "csf");

        Directory.CreateDirectory(
            socketDirectory);

        var socketPath
            = Path.Combine(
                socketDirectory,
                "global.sock");

        File.WriteAllText(
            socketPath,
            "");

        var run
            = await CsfProcess.RunAsync(
                Work,
                [
                    "--check",
                    WriteSource(
                        "F.cs"),
                ],
                RuntimeDirectory);

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.DoesNotContain(
            "daemon unavailable",
            run.StandardError,
            StringComparison.Ordinal);

        var daemons
            = DaemonProcesses.WithRuntimeDirectory(
                RuntimeDirectory);

        Assert.True(
            daemons.Count == 1,
            $"{daemons.Count} daemons: {string.Join(", ", daemons)}");

        var stop
            = await CsfProcess.RunAsync(
                Work,
                [
                    "daemon",
                    "--stop",
                ],
                RuntimeDirectory);

        Assert.True(
            stop.ExitCode == 0,
            stop.ToString());

        Assert.Empty(
            await DaemonProcesses.WaitUntilGoneAsync(
                RuntimeDirectory,
                TimeSpan.FromSeconds(
                    10)));

        Assert.False(
            File.Exists(
                socketPath));
    }

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess.RunAsync(
                _root,
                [
                    "daemon",
                    "--stop",
                ],
                RuntimeDirectory);
        }
        catch (TimeoutException)
        {
        }

        DaemonProcesses.Kill(
            DaemonProcesses.WithRuntimeDirectory(
                RuntimeDirectory));

        Directory.Delete(
            _root,
            recursive: true);
    }

    // Eight clients at once, no daemon running: without the spawn lock each would start a
    // daemon, unlinking the socket of the one before it and leaving daemons --stop cannot reach.
    // One daemon must serve all eight, and --stop leave none.
    [Fact]
    public async Task Eight_Concurrent_First_Uses_Start_One_Daemon_Which_Stop_Ends()
    {
        var files
            = Enumerable.Range(
                1,
                8)
                .Select(
                    index => WriteSource(
                        $"F{index}.cs"))
                .ToList();

        var runs
            = await Task.WhenAll(
                files
                    .Select(
                        file => CsfProcess.RunAsync(
                            Work,
                            [
                                "--check",
                                file,
                            ],
                            RuntimeDirectory)));

        foreach (var run in runs)
        {
            // 1 = would format; anything else is a failure of the run itself.
            Assert.True(
                run.ExitCode == 1,
                run.ToString());

            Assert.DoesNotContain(
                "daemon unavailable",
                run.StandardError,
                StringComparison.Ordinal);
        }

        var daemons
            = DaemonProcesses.WithRuntimeDirectory(
                RuntimeDirectory);

        Assert.True(
            daemons.Count == 1,
            $"{daemons.Count} daemons running after the first use: {string.Join(", ", daemons)}");

        var stop
            = await CsfProcess.RunAsync(
                Work,
                [
                    "daemon",
                    "--stop",
                ],
                RuntimeDirectory);

        Assert.True(
            stop.ExitCode == 0,
            stop.ToString());

        var left
            = await DaemonProcesses.WaitUntilGoneAsync(
                RuntimeDirectory,
                TimeSpan.FromSeconds(
                    10));

        Assert.True(
            left.Count == 0,
            $"{left.Count} daemons outlived --stop: {string.Join(", ", left)}");
    }

    private string WriteSource(
        string name)
    {
        var path
            = Path.Combine(
                Work,
                name);

        File.WriteAllText(
            path,
            "namespace N;\n\npublic class C\n{\n    public int X{get;set;}\n}\n");

        return path;
    }

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(
            RuntimeDirectory);

        Directory.CreateDirectory(
            Work);

        return Task.CompletedTask;
    }
}
