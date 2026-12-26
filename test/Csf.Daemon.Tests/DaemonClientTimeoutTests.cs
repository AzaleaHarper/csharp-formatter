using System.Diagnostics;
using System.Net.Sockets;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// A daemon that accepts connections and never answers, as a client sees it: the wait for
/// the first response ends at the response timeout, and the result says so, apart from a
/// daemon that could not be reached at all.
/// </summary>
public sealed class DaemonClientTimeoutTests
    : IDisposable
{
    private readonly Socket _silent;

    private readonly string _tempDir
        = Directory.CreateTempSubdirectory("csf-silent-")
            .FullName;

    public DaemonClientTimeoutTests()
    {
        // Bound and listening, never accepting: a connect completes in the kernel's backlog
        // and nothing is ever written back.
        _silent
            = new Socket(
                AddressFamily.Unix,
                SocketType.Stream,
                ProtocolType.Unspecified);

        _silent.Bind(
            new UnixDomainSocketEndPoint(SocketPath));

        _silent.Listen();
    }

    private static DaemonRequest Ping
        => new(
            Op: DaemonOp.Ping,
            Workspace: null);

    private string SocketPath
        => Path.Combine(
            _tempDir,
            "global.sock");

    [Fact]
    public async Task A_Daemon_That_Cannot_Be_Reached_Is_Not_A_Timeout()
    {
        var daemonClient
            = DaemonClient.FromExplicitPath(
                socketPath: Path.Combine(
                    _tempDir,
                    "nobody.sock"),
                responseTimeout: TimeSpan.FromMilliseconds(300));

        var contact
            = await daemonClient.ContactAsync(Ping);

        Assert.False(contact.TimedOut);

        Assert.Contains(
            "daemon connect failed",
            contact
                .Response
                .Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Daemon_That_Never_Answers_Leaves_A_Run_Not_Started()
    {
        var daemonClient
            = DaemonClient.FromExplicitPath(
                socketPath: SocketPath,
                responseTimeout: TimeSpan.FromMilliseconds(300));

        var result
            = await daemonClient.RunAsync(
                new DaemonRequest(
                    Op: DaemonOp.Run,
                    Workspace: null),
                TextWriter.Null,
                TextWriter.Null);

        Assert.Equal(
            DaemonRunOutcome.NotStarted,
            result.Outcome);

        Assert.Contains(
            "did not answer within 300ms",
            result.Error,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Daemon_That_Never_Answers_Times_Out_The_Request()
    {
        var daemonClient
            = DaemonClient.FromExplicitPath(
                socketPath: SocketPath,
                responseTimeout: TimeSpan.FromMilliseconds(300));

        var stopwatch
            = Stopwatch.StartNew();

        var contact
            = await daemonClient.ContactAsync(Ping);

        Assert.True(
            stopwatch.Elapsed
                < TimeSpan.FromSeconds(5),
            $"the request took {stopwatch.Elapsed}");

        Assert.True(contact.TimedOut);

        Assert.Equal(
            DaemonStatus.Errored,
            contact
                .Response
                .Status);

        Assert.Contains(
            "did not answer within 300ms",
            contact
                .Response
                .Error,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Daemon_That_Never_Reads_The_Request_Times_Out_The_Request(
        bool isRun)
    {
        // A request larger than the socket buffers waits in the write until the daemon
        // reads. A Windows pipe has no buffer at all: there every request waits so.
        DaemonRequest daemonRequest
            = new(
                Op: isRun
                    ? DaemonOp.Run
                    : DaemonOp.Ping,
                Workspace: new string(
                    'w',
                    8
                        * 1024
                        * 1024));

        var daemonClient
            = DaemonClient.FromExplicitPath(
                socketPath: SocketPath,
                responseTimeout: TimeSpan.FromMilliseconds(300));

        async Task<string?> ContactErrorAsync()
        {
            var contact
                = await daemonClient.ContactAsync(daemonRequest);

            Assert.True(contact.TimedOut);

            return contact
                .Response
                .Error;
        }

        async Task<string?> RunErrorAsync()
        {
            var result
                = await daemonClient.RunAsync(
                    daemonRequest,
                    TextWriter.Null,
                    TextWriter.Null);

            Assert.Equal(
                DaemonRunOutcome.NotStarted,
                result.Outcome);

            return result.Error;
        }

        var error
            = isRun
            ? RunErrorAsync()
            : ContactErrorAsync();

        Assert.Contains(
            "did not answer within 300ms",
            await error.WaitAsync(
                TimeSpan.FromSeconds(30)),
            StringComparison.Ordinal);
    }

    public void Dispose()
    {
        _silent.Dispose();

        Directory.Delete(
            _tempDir,
            recursive: true);
    }
}
