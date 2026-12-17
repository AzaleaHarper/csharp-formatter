using System.Text;
using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The daemon reads one request line of at most <see cref="DaemonServer.MaxRequestLineLength"/>
/// characters. A longer one is answered <c>errored</c> and its connection closed, with the rest
/// of it unread, so that whatever writes into the socket cannot take the daemon's memory. The
/// connection is a scripted stream behind a fake transport: the request is generated as it is
/// read, and what the server writes back is kept past the close.
/// </summary>
public sealed class DaemonRequestLineTests
{
    [Fact]
    public async Task A_Request_Ending_In_Carriage_Return_And_Newline_Is_Served()
    {
        var daemonResponse
            = await ServeAsync(
                new ScriptedConnection(
                    DaemonSerializer
                        .SerializeRequest(
                            DaemonRequest
                                .Control(
                                    DaemonOp.Ping)),
                    0,
                    "\r\n"));

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse
                    .Status);
    }

    [Fact]
    public async Task A_Request_Longer_Than_The_Cap_Is_Refused_Before_It_Is_Read_Whole()
    {
        var fill
            = DaemonServer.MaxRequestLineLength
                + 1024 * 1024;

        ScriptedConnection connection
            = new(
                "{\"op\":\"ping\",\"workspace\":\"",
                fill,
                "\"}\n");

        var daemonResponse
            = await ServeAsync(
                connection);

        Assert
            .Equal(
                DaemonStatus.Errored,
                daemonResponse
                    .Status);

        Assert
            .Contains(
                "request longer than 64 MiB",
                daemonResponse
                    .Error,
                StringComparison.Ordinal);

        Assert
            .True(
                connection.BytesServed < connection.Length,
                $"the server read all {connection.BytesServed} bytes of the over-long request");
    }

    [Fact]
    public async Task A_Request_Without_A_Newline_Is_Served_At_The_End_Of_The_Stream()
    {
        var daemonResponse
            = await ServeAsync(
                new ScriptedConnection(
                    DaemonSerializer
                        .SerializeRequest(
                            DaemonRequest
                                .Control(
                                    DaemonOp.Ping)),
                    0,
                    ""));

        Assert
            .Equal(
                DaemonStatus.Ok,
                daemonResponse
                    .Status);
    }

    // Serves the one connection and returns the one response the server wrote to it.
    private static async Task<DaemonResponse> ServeAsync(
        ScriptedConnection connection)
    {
        using DaemonServer daemonServer
            = new(
                socketPath: "scripted",
                transportFactory: new OneConnectionTransport(
                    connection),
                workspaceRoot: Path.GetTempPath());

        using CancellationTokenSource stop
            = new();

        var serving
            = daemonServer
                .RunAsync(
                    stop
                        .Token);

        await connection
            .Closed
            .WaitAsync(
                TimeSpan
                    .FromSeconds(
                        60));

        stop
            .Cancel();

        try
        {
            await serving;
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        var line
            = connection
                .Written
                .TrimEnd(
                    '\n');

        return DaemonSerializer
            .DeserializeResponse(
                line)
            ?? throw new InvalidOperationException(
                $"the server answered '{line}'");
    }

    private sealed class OneConnectionListener(
        Stream connection)
        : IDaemonListener
    {
        private bool _accepted;

        public async Task<Stream> AcceptAsync(
            CancellationToken cancellationToken)
        {
            if (!_accepted)
            {
                _accepted
                    = true;

                return connection;
            }

            await Task
                .Delay(
                    Timeout.InfiniteTimeSpan,
                    cancellationToken);

            throw new OperationCanceledException(
                cancellationToken);
        }

        public void Dispose() { }

        public void Start() { }
    }

    // A transport whose listener yields the one connection, then waits to be stopped.
    private sealed class OneConnectionTransport(
        Stream connection)
        : IDaemonTransportFactory
    {
        public IDaemonConnector CreateConnector(
            string endpoint)
            => throw new NotSupportedException();

        public IDaemonListener CreateListener(
            string endpoint)
            => new OneConnectionListener(
                connection);

        public Task<bool> IsListeningAsync(
            string endpoint,
            CancellationToken cancellationToken)
            => Task
                .FromResult(
                    true);
    }

    // A connection whose request is a head, a run of 'a' of the given length, and a tail,
    // produced as the server reads, and whose response is kept past the close.
    private sealed class ScriptedConnection(
        string head,
        long fill,
        string tail)
        : Stream
    {
        private readonly TaskCompletionSource _closed
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly byte[] _head
            = Encoding
                .UTF8
                .GetBytes(
                    head);

        private readonly byte[] _tail
            = Encoding
                .UTF8
                .GetBytes(
                    tail);

        private readonly MemoryStream _written
            = new();

        public long BytesServed { get; private set; }

        public override bool CanRead
            => true;

        public override bool CanSeek
            => false;

        public override bool CanWrite
            => true;

        public Task Closed
            => _closed
                .Task;

        public override long Length
            => _head
                .Length
                + fill
                + _tail
                    .Length;

        public override long Position
        {
            get
                => BytesServed;
            set
                => throw new NotSupportedException();
        }

        public string Written
            => Encoding
                .UTF8
                .GetString(
                    _written
                        .ToArray());

        protected override void Dispose(
            bool disposing)
        {
            _closed
                .TrySetResult();

            base
                .Dispose(
                    disposing);
        }

        public override void Flush() { }

        public override int Read(
            byte[] buffer,
            int offset,
            int count)
        {
            var served
                = 0;

            while (served < count
                && BytesServed < Length)
            {
                buffer[offset + served]
                    = ByteAt(
                        BytesServed);

                served++;

                BytesServed++;
            }

            return served;
        }

        private byte ByteAt(
            long position)
        {
            if (position < _head.Length)
            {
                return _head[position];
            }

            if (position
                < _head.Length + fill)
            {
                return (byte)'a';
            }

            return _tail[position - _head.Length - fill];
        }

        public override long Seek(
            long offset,
            SeekOrigin origin)
            => throw new NotSupportedException();

        public override void SetLength(
            long value)
            => throw new NotSupportedException();

        public override void Write(
            byte[] buffer,
            int offset,
            int count)
            => _written
                .Write(
                    buffer,
                    offset,
                    count);
    }
}
