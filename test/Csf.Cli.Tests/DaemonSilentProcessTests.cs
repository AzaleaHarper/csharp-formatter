using System.Collections.Concurrent;
using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The commands against a daemon that accepts connections and never answers: none may hang.
/// A format run falls back to in-process after one clear line, and the daemon commands say
/// what is wrong and exit non-zero. No client starts a second daemon over a silent one.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonSilentProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-silent-")
            .FullName;

    private readonly ConcurrentBag<Stream> _connections
        = new();

    private readonly IDaemonListener _silent;

    private readonly CancellationTokenSource _stop
        = new();

    public DaemonSilentProcessTests()
    {
        Directory.CreateDirectory(
            Path.Combine(
                RuntimeDirectory,
                "csf"));

        Directory.CreateDirectory(Work);

        _silent
            = DaemonTransport.Default
                .CreateListener(
                    RuntimeEndpoint.Of(RuntimeDirectory));

        _silent.Start();

        _
            = AcceptAndSayNothingAsync();
    }

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string Work
        => Path.Combine(
            _root,
            "work");

    public void Dispose()
    {
        _stop.Cancel();

        _silent.Dispose();

        foreach (var connection in _connections)
        {
            connection.Dispose();
        }

        DaemonProcesses.Kill(
            DaemonProcesses.WithRuntimeDirectory(RuntimeDirectory));

        Directory.Delete(
            _root,
            recursive: true);
    }

    [Fact]
    public async Task Every_Command_Ends_With_A_Clear_Line_And_No_Second_Daemon()
    {
        var file
            = Path.Combine(
                Work,
                "F.cs");

        File.WriteAllText(
            file,
            "namespace N;\n\npublic class C\n{\n    public int X{get;set;}\n}\n");

        var runs
            = await Task.WhenAll(
                CsfProcess.RunAsync(
                    Work,
                    [
                        "--check",
                        file,
                    ],
                    RuntimeDirectory),
                CsfProcess.RunAsync(
                    Work,
                    [
                        "daemon",
                        "--stop",
                    ],
                    RuntimeDirectory),
                CsfProcess.RunAsync(
                    Work,
                    [
                        "daemon",
                        "--status",
                    ],
                    RuntimeDirectory));

        var check
            = runs[0];

        // The file would be formatted: the run went in-process after the daemon's silence.
        Assert.True(
            check.ExitCode == 1,
            check.ToString());

        Assert.Contains(
            "csf: daemon unavailable (the daemon at '",
            check.StandardError,
            StringComparison.Ordinal);

        Assert.Contains(
            "did not answer within 10s",
            check.StandardError,
            StringComparison.Ordinal);

        Assert.Contains(
            "; formatting in-process",
            check.StandardError,
            StringComparison.Ordinal);

        var stop
            = runs[1];

        Assert.True(
            stop.ExitCode == 1,
            stop.ToString());

        Assert.Contains(
            "did not answer within 10s",
            stop.StandardError,
            StringComparison.Ordinal);

        var status
            = runs[2];

        Assert.True(
            status.ExitCode == 1,
            status.ToString());

        Assert.Contains(
            "csf: daemon unavailable: the daemon at '",
            status.StandardError,
            StringComparison.Ordinal);

        Assert.Empty(
            DaemonProcesses.WithRuntimeDirectory(RuntimeDirectory));
    }

    // Every connection is taken and held open, and none is ever answered.
    private async Task AcceptAndSayNothingAsync()
    {
        try
        {
            while (true)
            {
                _connections.Add(
                    await _silent.AcceptAsync(_stop.Token));
            }
        }
        catch (Exception)
        when (_stop.IsCancellationRequested)
        {
            // The test is over.
        }
    }
}
