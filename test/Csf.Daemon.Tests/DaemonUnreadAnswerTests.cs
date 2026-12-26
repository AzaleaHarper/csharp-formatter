using System.Diagnostics;
using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// A client that asks for a run and never reads the answer. A Windows pipe has no buffer:
/// there what the daemon writes to such a client waits in the write.
/// </summary>
public sealed class DaemonUnreadAnswerTests
    : IDisposable
{
    private readonly string _tempDir
        = Directory.CreateTempSubdirectory("csf-unread-")
            .FullName;

    [Fact]
    public async Task A_Client_That_Does_Not_Read_Holds_The_Daemon_For_A_While_Only()
    {
        var socketPath
            = Path.Combine(
                _tempDir,
                "test.sock");

        TaskCompletionSource written
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        using DaemonServer server
            = new(
                runHandler: (_,
                             _,
                             _,
                             _,
                             _) => Task.FromResult(1),
                socketPath: socketPath,
                transportFactory: new FirstUnreadTransportFactory(written),
                workspaceRoot: _tempDir);

        using CancellationTokenSource stop = new();

        var serving
            = server.RunAsync(stop.Token);

        DaemonRequest run
            = new(
                Op: DaemonOp.Run,
                Workspace: _tempDir);

        await using var unreading
            = await new UnixSocketDaemonTransportFactory()
                .CreateConnector(socketPath)
                .ConnectAsync(CancellationToken.None);

        await unreading.WriteAsync(
            System.Text.Encoding.UTF8
                .GetBytes(
                    DaemonSerializer.SerializeRequest(run)
                        + "\n"));

        // The daemon has asked, and its question waits to be read.
        await written
            .Task
            .WaitAsync(DaemonTestWait.Ceiling);

        Task<DaemonRunResult> AskAsync()
            => DaemonClient.FromExplicitPath(
                socketPath,
                DaemonTestWait.Ceiling)
                .RunAsync(
                    run,
                    TextWriter.Null,
                    TextWriter.Null);

        Assert.Equal(
            DaemonRunOutcome.Busy,
            (await AskAsync()).Outcome);

        var waited
            = Stopwatch.StartNew();

        DaemonRunResult next;

        do
        {
            await Task.Delay(100);

            next
                = await AskAsync();
        }
        while (next.Outcome == DaemonRunOutcome.Busy
            && waited.Elapsed
                < TimeSpan.FromSeconds(30));

        Assert.Equal(
            DaemonRunOutcome.Completed,
            next.Outcome);

        stop.Cancel();

        // The connection has ended too, or the daemon could not stop.
        await serving.WaitAsync(
            TimeSpan.FromSeconds(20));
    }

    public void Dispose()
        => Directory.Delete(
            _tempDir,
            recursive: true);

    private sealed class FirstUnreadListener(
        IDaemonListener inner,
        TaskCompletionSource written)
        : IDaemonListener
    {
        private bool _first
            = true;

        public async Task<Stream> AcceptAsync(
            CancellationToken cancellationToken)
        {
            var connection
                = await inner.AcceptAsync(cancellationToken);

            if (!_first)
            {
                return connection;
            }

            _first
                = false;

            return new UnreadStream(
                connection,
                written);
        }

        public void Dispose()
            => inner.Dispose();

        public void Start()
            => inner.Start();
    }

    private sealed class FirstUnreadTransportFactory(
        TaskCompletionSource written)
        : IDaemonTransportFactory
    {
        private readonly UnixSocketDaemonTransportFactory _inner
            = new();

        public IDaemonConnector CreateConnector(
            string endpoint)
            => _inner.CreateConnector(endpoint);

        public IDaemonListener CreateListener(
            string endpoint)
            => new FirstUnreadListener(
                _inner.CreateListener(endpoint),
                written);

        public Task<bool> IsListeningAsync(
            string endpoint,
            CancellationToken cancellationToken)
            => _inner.IsListeningAsync(
                endpoint,
                cancellationToken);
    }

    // Each write waits until it is cancelled, as to a client that does not read.
    private sealed class UnreadStream(
        Stream inner,
        TaskCompletionSource written)
        : Stream
    {
        public override bool CanRead
            => true;

        public override bool CanSeek
            => false;

        public override bool CanWrite
            => true;

        public override long Length
            => throw new NotSupportedException();

        public override long Position
        {
            get
                => throw new NotSupportedException();
            set
                => throw new NotSupportedException();
        }

        protected override void Dispose(
            bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override void Flush() { }

        public override Task FlushAsync(
            CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override int Read(
            byte[] buffer,
            int offset,
            int count)
            => inner.Read(
                buffer,
                offset,
                count);

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
            => inner.ReadAsync(
                buffer,
                cancellationToken);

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
            => throw new NotSupportedException();

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            written.TrySetResult();

            await Task.Delay(
                Timeout.Infinite,
                cancellationToken);
        }
    }
}
