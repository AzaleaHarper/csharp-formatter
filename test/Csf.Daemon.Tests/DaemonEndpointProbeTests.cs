using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The liveness probe behind <see cref="IDaemonTransportFactory.IsListeningAsync"/>, on both
/// transports: what it sends the daemon, and what it makes of an endpoint nobody holds, one
/// held by something that does not answer, and a Unix socket file nobody answers on.
/// </summary>
public sealed class DaemonEndpointProbeTests
    : IDisposable
{
    private static readonly NamedPipeDaemonTransportFactory PipeFactory
        = new();

    private static readonly UnixSocketDaemonTransportFactory SocketFactory
        = new();

    private readonly string _tempDir
        = Directory.CreateTempSubdirectory(
            "csf-probe-")
            .FullName;

    private static string PipeName
        => $"csf-test-probe-{Guid.NewGuid():N}";

    private string SocketPath
        => Path.Combine(
            _tempDir,
            "probe.sock");

    /// <summary>
    /// A daemon that takes the connection and never answers holds the endpoint all the same:
    /// it is the one --stop reports with its pid, and no other daemon could bind in its place.
    /// </summary>
    [Fact]
    public async Task A_Listener_That_Takes_The_Connection_And_Does_Not_Answer_Is_Listening()
    {
        using var listener
            = SocketFactory
                .CreateListener(
                    SocketPath);

        listener.Start();

        Assert.True(
            await SocketFactory
                .IsListeningAsync(
                    SocketPath,
                    CancellationToken.None));
    }

    [Fact]
    public async Task A_Pipe_Nobody_Holds_Is_Not_Listening()
        => Assert.False(
            await PipeFactory
                .IsListeningAsync(
                    PipeName,
                    CancellationToken.None));

    /// <summary>
    /// A socket file left behind by a daemon that died is not listening: read as listening, it
    /// would leave --stop waiting its whole endpoint-gone timeout.
    /// </summary>
    [Fact]
    public async Task A_Socket_File_Nobody_Answers_On_Is_Not_Listening()
    {
        await File.WriteAllTextAsync(
            SocketPath,
            "");

        Assert.False(
            await SocketFactory
                .IsListeningAsync(
                    SocketPath,
                    CancellationToken.None));
    }

    [Fact]
    public async Task A_Socket_Path_Without_A_File_Is_Not_Listening()
        => Assert.False(
            await SocketFactory
                .IsListeningAsync(
                    SocketPath,
                    CancellationToken.None));

    /// <summary>
    /// A daemon that accepted and stopped reading still holds the endpoint, and the probe
    /// does not wait on it past AnswerWait.
    /// </summary>
    [Fact]
    public async Task A_Write_That_Never_Completes_Still_Reads_As_Listening()
    {
        var started
            = System.Diagnostics.Stopwatch.StartNew();

        Assert.True(
            await DaemonEndpointProbe.IsListeningAsync(
                new StreamConnector(
                    new RecordingStream(
                        writeNeverCompletes: true)),
                CancellationToken.None));

        Assert.True(
            started.Elapsed
                < DaemonEndpointProbe.AnswerWait * 5);
    }

    public void Dispose()
    {
        Directory.Delete(
            _tempDir,
            recursive: true);
    }

    /// <summary>
    /// The probe sends a request the daemon can read, a ping, and reads the daemon's answer: a
    /// probe that connected and dropped the connection would leave the daemon answering
    /// "malformed request" into a closed stream on every poll.
    /// </summary>
    [Fact]
    public async Task Probe_Over_A_Pipe_Sends_A_Ping()
        => await AssertProbeSendsAPingAsync(
            PipeFactory,
            PipeName);

    [Fact]
    public async Task Probe_Over_A_Unix_Socket_Sends_A_Ping()
        => await AssertProbeSendsAPingAsync(
            SocketFactory,
            SocketPath);

    private static async Task AssertProbeSendsAPingAsync(
        IDaemonTransportFactory factory,
        string endpoint)
    {
        using var listener
            = factory
                .CreateListener(
                    endpoint);

        listener.Start();

        var served
            = ServeOneRequestAsync(
                listener);

        var listening
            = await factory
                .IsListeningAsync(
                    endpoint,
                    CancellationToken.None);

        var request
            = await served
                .WaitAsync(
                    TimeSpan.FromSeconds(
                        5));

        Assert.True(
            listening);

        Assert.NotNull(
            request);

        Assert.Equal(
            DaemonOp.Ping,
            request.Op);
    }

    // What the daemon's accept loop sees of the probe: the one request line, deserialized as
    // the server does it (null for a malformed or empty request), answered ok.
    private static async Task<DaemonRequest?> ServeOneRequestAsync(
        IDaemonListener listener)
    {
        await using var connection
            = await listener
                .AcceptAsync(
                    CancellationToken.None);

        using StreamReader streamReader
            = new(
                connection,
                leaveOpen: true);

        var line
            = await streamReader.ReadLineAsync();

        await AnswerOkAsync(
            connection);

        return DaemonSerializer.DeserializeRequest(
            line);
    }

    // The probe gives the daemon DaemonEndpointProbe.AnswerWait for this answer and then
    // closes; a cold test host on a starved runner has missed that. The answer only lets the
    // probe end early, and the daemon itself drops a reply whose client has gone
    // (DaemonServer.DeliverAsync), so one that finds the probe gone says nothing about the
    // probe. A pipe that broke under the write throws again from the writer's closing flush,
    // so the writer lives inside the guard.
    private static async Task AnswerOkAsync(
        Stream connection)
    {
        try
        {
            await using StreamWriter streamWriter
                = new(
                    connection,
                    leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\n",
                };

            await streamWriter
                .WriteLineAsync(
                    DaemonSerializer.SerializeResponse(
                        DaemonResponse.OfStatus(
                            DaemonStatus.Ok)));
        }
        catch (Exception exception)
        when (exception is IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// The ping is written on the caller's token alone: a write that shared the answer's
    /// deadline could find it already expired on a loaded machine and send nothing, leaving
    /// the daemon a connection with no request on it.
    /// </summary>
    [Fact]
    public async Task The_Ping_Is_Not_Written_Against_The_Answer_Deadline()
    {
        RecordingStream stream
            = new();

        Assert.True(
            await DaemonEndpointProbe.IsListeningAsync(
                new StreamConnector(
                    stream),
                CancellationToken.None));

        Assert.Equal(
            [
                false,
            ],
            stream.WriteTokensCouldCancel);
    }

    // Answers every read with an ok line, and records whether each write's token could be
    // cancelled.
    private sealed class RecordingStream(
        bool writeNeverCompletes = false)
        : MemoryStream
    {
        private readonly byte[] _answer
            = "{\"ok\":true}\n"u8
                .ToArray();

        private int _answered;

        public List<bool> WriteTokensCouldCancel { get; }
            = [];

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            var count
                = Math.Min(
                    buffer.Length,
                    _answer.Length - _answered);

            _answer
                .AsMemory(
                    _answered,
                    count)
                .CopyTo(
                    buffer);

            _answered
                += count;

            return ValueTask.FromResult(
                count);
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            WriteTokensCouldCancel
                .Add(
                    cancellationToken.CanBeCanceled);

            if (writeNeverCompletes)
            {
                await Task.Delay(
                    Timeout.Infinite,
                    cancellationToken);
            }
        }
    }

    private sealed class StreamConnector(
        Stream stream)
        : IDaemonConnector
    {
        public Task<Stream> ConnectAsync(
            CancellationToken cancellationToken)
            => Task.FromResult(
                stream);
    }
}
