using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The words <see cref="DaemonUnresponsive.Describe"/> gives a client whose daemon took
/// the connection and never answered: the caller's error (or the stock one) first, then
/// the process to end, named by pid when the pid file beside the endpoint says which.
/// </summary>
public sealed class DaemonUnresponsiveTests
    : IDisposable
{
    private readonly string _tempDir
        = Directory
            .CreateTempSubdirectory(
                "csf-unresponsive-")
            .FullName;

    [Fact]
    public void A_Given_Error_Replaces_The_Stock_Opening()
    {
        var endpoint
            = Endpoint();

        Assert
            .Equal(
                "no response within 2s; end the daemon process, and the next run starts a fresh one",
                DaemonUnresponsive
                    .Describe(
                        endpoint,
                        error: "no response within 2s"));
    }

    [Fact]
    public void A_Given_Error_Still_Names_The_Process_When_The_Pid_File_Says_Which()
    {
        var endpoint
            = Endpoint();

        File
            .WriteAllText(
                DaemonPidFile
                    .PathFor(
                        endpoint),
                "77");

        Assert
            .Equal(
                "no response within 2s; its process id is 77: end it, and the next run starts a fresh daemon",
                DaemonUnresponsive
                    .Describe(
                        endpoint,
                        error: "no response within 2s"));
    }

    [Fact]
    public void An_Unreadable_Pid_File_Falls_Back_To_The_Nameless_Message()
    {
        var endpoint
            = Endpoint();

        File
            .WriteAllText(
                DaemonPidFile
                    .PathFor(
                        endpoint),
                "garbage");

        Assert
            .EndsWith(
                "; end the daemon process, and the next run starts a fresh one",
                DaemonUnresponsive
                    .Describe(
                        endpoint,
                        error: null));
    }

    public void Dispose()
    {
        Directory
            .Delete(
                _tempDir,
                recursive: true);
    }

    [Fact]
    public void With_A_Pid_File_The_Message_Names_The_Process_To_End()
    {
        var endpoint
            = Endpoint();

        File
            .WriteAllText(
                DaemonPidFile
                    .PathFor(
                        endpoint),
                "4242");

        Assert
            .Equal(
                $"the daemon at '{endpoint}' did not answer; its process id is 4242: end it, and the next run starts a fresh daemon",
                DaemonUnresponsive
                    .Describe(
                        endpoint,
                        error: null));
    }

    [Fact]
    public void Without_A_Pid_File_The_Stock_Message_Names_The_Endpoint_And_Asks_To_End_The_Process()
    {
        var endpoint
            = Endpoint();

        Assert
            .Equal(
                $"the daemon at '{endpoint}' did not answer; end the daemon process, and the next run starts a fresh one",
                DaemonUnresponsive
                    .Describe(
                        endpoint,
                        error: null));
    }

    private string Endpoint()
        => Path
            .Combine(
                _tempDir,
                "global.sock");
}
