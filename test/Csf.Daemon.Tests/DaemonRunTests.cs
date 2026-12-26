using System.Diagnostics;
using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The <c>op:"run"</c> exchange between <see cref="DaemonClient.RunAsync"/> and the server:
/// what a run writes reaches the client in order, the run's exit code ends it, a second run
/// is turned away while one is served, and a run in progress keeps the daemon up.
/// </summary>
public sealed class DaemonRunTests
{
    private static readonly TimeSpan LongestIdleTimeout
        = TimeSpan.FromSeconds(32);

    [Fact]
    public async Task A_Client_That_Never_Says_It_Still_Waits_Holds_The_Daemon_For_A_While_Only()
    {
        var runs
            = 0;

        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 _,
                 _) => Task.FromResult(
                     Interlocked.Increment(ref runs)));

        await using var silent
            = await new UnixSocketDaemonTransportFactory()
                .CreateConnector(daemon.SocketPath)
                .ConnectAsync(CancellationToken.None);

        await silent.WriteAsync(
            System.Text.Encoding.UTF8
                .GetBytes(
                    DaemonSerializer.SerializeRequest(RunRequest())
                        + "\n"));

        using StreamReader streamReader
            = new(
                silent,
                leaveOpen: true);

        Assert.Equal(
            DaemonStatus.Ready,
            DaemonSerializer.DeserializeResponse(
                await streamReader.ReadLineAsync())?.Status);

        var turnedAway
            = 0;

        var waited
            = Stopwatch.StartNew();

        DaemonRunResult next;

        while ((next
            = await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null))
            .Outcome
            == DaemonRunOutcome.Busy
            && waited.Elapsed < DaemonTestWait.Ceiling)
        {
            turnedAway++;

            await Task.Delay(100);
        }

        Assert.Equal(
            new DaemonRunResult(
                Error: null,
                ExitCode: 1,
                Outcome: DaemonRunOutcome.Completed),
            next);

        Assert.True(
            turnedAway > 0,
            "the daemon should be taken while it waits for the first client's word");
    }

    [Fact]
    public async Task A_Daemon_That_Is_Not_There_Starts_No_Run()
    {
        var result
            = await DaemonClient.FromExplicitPath(
                Path.Combine(
                    Path.GetTempPath(),
                    $"csf-absent-{Guid.NewGuid():N}.sock"))
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        Assert.Equal(
            DaemonRunOutcome.NotStarted,
            result.Outcome);
    }

    [Fact]
    public async Task A_Daemon_That_Serves_No_Runs_Starts_None()
    {
        await using var daemon
            = TestDaemon.Start(runHandler: null);

        var result
            = await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        Assert.Equal(
            DaemonRunOutcome.NotStarted,
            result.Outcome);
    }

    [Fact]
    public async Task A_Daemon_Told_To_Stop_Finishes_The_Run_It_Serves_First()
    {
        TaskCompletionSource entered
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        TaskCompletionSource release
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var daemon
            = TestDaemon.Start(
                async (_,
                       _,
                       _,
                       _,
                       _) =>
                {
                    entered.TrySetResult();

                    await release.Task;

                    return 5;
                });

        var run
            = daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        await entered
            .Task
            .WaitAsync(DaemonTestWait.Ceiling);

        await daemon
            .Stop
            .CancelAsync();

        await Task.Delay(300);

        Assert.False(
            daemon
                .Server
                .IsCompleted,
            "the daemon stopped with a run in progress");

        release.SetResult();

        Assert.Equal(
            5,
            (await run).ExitCode);

        await daemon
            .Server
            .WaitAsync(DaemonTestWait.Ceiling);
    }

    [Fact]
    public async Task A_Run_Is_Turned_Away_While_Another_Is_Served()
    {
        TaskCompletionSource entered
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        TaskCompletionSource release
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var daemon
            = TestDaemon.Start(
                async (_,
                       _,
                       _,
                       _,
                       _) =>
                {
                    entered.TrySetResult();

                    await release.Task;

                    return 0;
                });

        var first
            = daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        await entered
            .Task
            .WaitAsync(DaemonTestWait.Ceiling);

        Assert.Equal(
            DaemonRunOutcome.Busy,
            (await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null))
                .Outcome);

        release.SetResult();

        Assert.Equal(
            DaemonRunOutcome.Completed,
            (await first).Outcome);

        entered
            = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Assert.Equal(
            DaemonRunOutcome.Completed,
            (await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null))
                .Outcome);
    }

    [Fact]
    public async Task A_Run_Its_Client_Has_Given_Up_Is_Not_Done()
    {
        // The daemon takes the connection two seconds late, and the client waits one: told
        // that nothing was done, it formats in its own process. The daemon, once it reads the
        // request, must not format the same files as well.
        var runs
            = 0;

        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 started,
                 _) =>
                {
                    started();

                    Interlocked.Increment(ref runs);

                    return Task.FromResult(0);
                },
                transportFactory: new LateTransportFactory(
                    TimeSpan.FromSeconds(2)));

        var givenUp
            = await DaemonClient.FromExplicitPath(
                daemon.SocketPath,
                TimeSpan.FromSeconds(1))
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        Assert.Equal(
            DaemonRunOutcome.NotStarted,
            givenUp.Outcome);

        // Connections are taken in turn, so this run comes after the one that was given up; it
        // may find the daemon still asking for the first one's client.
        DaemonRunResult next;

        var waited
            = Stopwatch.StartNew();

        do
        {
            next
                = await DaemonClient.FromExplicitPath(
                    daemon.SocketPath,
                    DaemonTestWait.Ceiling)
                    .RunAsync(
                        RunRequest(),
                        TextWriter.Null,
                        TextWriter.Null);
        }
        while (next.Outcome == DaemonRunOutcome.Busy
            && waited.Elapsed < DaemonTestWait.Ceiling);

        Assert.Equal(
            DaemonRunOutcome.Completed,
            next.Outcome);

        Assert.Equal(
            1,
            runs);
    }

    [Fact]
    public async Task A_Run_Longer_Than_The_Idle_Timeout_Keeps_The_Daemon_Up()
    {
        // The daemon counts its idle time from its start and from each connection it takes, so
        // the run has to reach it within one idle timeout, and on a machine busy enough a
        // second is not enough for that: the daemon is then gone before the run, as it should
        // be, which says nothing about a run in progress. A run counts when it began within
        // half the idle timeout, since no idle time can have run out before it; when it did
        // not, the same is tried with twice the timeout. A run that counts is not repeated.
        for (var idleTimeout
                 = TimeSpan.FromSeconds(1);
             ;
             idleTimeout *= 2)
        {
            TaskCompletionSource beganInTime
                = new(TaskCreationOptions.RunContinuationsAsynchronously);

            TaskCompletionSource lastedLongEnough
                = new(TaskCreationOptions.RunContinuationsAsynchronously);

            TaskCompletionSource mayEnd
                = new(TaskCreationOptions.RunContinuationsAsynchronously);

            var sinceTheStart
                = Stopwatch.StartNew();

            await using var daemon
                = TestDaemon.Start(
                    async (_,
                           _,
                           _,
                           started,
                           _) =>
                    {
                        started();

                        if (sinceTheStart.Elapsed
                            < idleTimeout / 2)
                        {
                            beganInTime.SetResult();

                            await Task.Delay(
                                idleTimeout * 2.5,
                                CancellationToken.None);

                            lastedLongEnough.SetResult();

                            await mayEnd.Task;
                        }

                        return 0;
                    },
                    idleTimeout: idleTimeout);

            var run
                = daemon
                    .Client
                    .RunAsync(
                        RunRequest(),
                        TextWriter.Null,
                        TextWriter.Null);

            try
            {
                if (await Task.WhenAny(
                    run,
                    lastedLongEnough.Task)
                    != run)
                {
                    // The run has lasted two and a half idle timeouts and stays in progress
                    // until it is let go below: what the daemon has decided by now, it decided
                    // during the run, however long this test took to get here. Once the run is
                    // over the daemon is idle again, and may rightly have stopped by the time a
                    // slow machine looks.
                    var stopReason
                        = daemon.StopReason;

                    var stopped
                        = daemon
                            .Server
                            .IsCompleted;

                    mayEnd.SetResult();

                    Assert.Null(stopReason);

                    Assert.False(
                        stopped,
                        "the daemon went idle during a run");

                    Assert.Equal(
                        DaemonRunOutcome.Completed,
                        (await run).Outcome);

                    return;
                }
            }
            finally
            {
                // A run left held open would hold the daemon's shutdown with it.
                mayEnd.TrySetResult();
            }

            var outcome
                = (await run).Outcome;

            Assert.False(
                beganInTime
                    .Task
                    .IsCompleted,
                $"a run that began in time ended early, as {outcome}");

            Assert.True(
                idleTimeout < LongestIdleTimeout,
                $"no run reached the daemon within half its idle timeout, the last one {idleTimeout.TotalSeconds:F0}s; that run ended as {outcome}");
        }
    }

    [Fact]
    public async Task A_Run_Over_Standard_Input_Gives_The_Handler_The_Source()
    {
        await using var daemon
            = TestDaemon.Start(
                async (_,
                       output,
                       request,
                       _,
                       cancellationToken) =>
                {
                    await output.WriteAsync(
                        request
                            .Source
                            .AsMemory(),
                        cancellationToken);

                    return 0;
                });

        List<string> writes
            = new();

        var result
            = await daemon
                .Client
                .RunAsync(
                    RunRequest() with
                    {
                        Source = "class A{}\n",
                    },
                    TextWriter.Null,
                    new RecordingWriter(
                        "stdout",
                        writes));

        Assert.Equal(
            DaemonRunOutcome.Completed,
            result.Outcome);

        Assert.Equal(
            [
                "stdout:class A{}\n",
            ],
            writes);
    }

    [Fact]
    public async Task A_Run_Sends_Its_Writes_In_Order_And_Ends_With_Its_Exit_Code()
    {
        await using var daemon
            = TestDaemon.Start(
                (error,
                 output,
                 request,
                 _,
                 _) =>
                {
                    output.Write("1");

                    error.WriteLine("2");

                    output.WriteLine(
                        string.Join(
                            ',',
                            request.Files!));

                    return Task.FromResult(3);
                });

        List<string> writes
            = [];

        var result
            = await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    new RecordingWriter(
                        "err",
                        writes),
                    new RecordingWriter(
                        "out",
                        writes));

        Assert.Equal(
            new DaemonRunResult(
                Error: null,
                ExitCode: 3,
                Outcome: DaemonRunOutcome.Completed),
            result);

        Assert.Equal(
            [
                "out:1",
                $"err:2{Environment.NewLine}",
                $"out:/a.cs,/b.cs{Environment.NewLine}",
            ],
            writes);
    }

    [Fact]
    public async Task A_Run_That_Fails_After_It_Begins_Is_Interrupted_Though_It_Wrote_Nothing()
    {
        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 started,
                 _) =>
                {
                    started();

                    throw new InvalidOperationException("the run broke");
                });

        Assert.Equal(
            DaemonRunOutcome.Interrupted,
            (await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null))
                .Outcome);
    }

    [Fact]
    public async Task A_Run_That_Fails_Before_It_Begins_Is_Not_Started()
    {
        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 _,
                 _) => throw new DirectoryNotFoundException("no such folder"));

        var result
            = await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        Assert.Equal(
            new DaemonRunResult(
                Error: "the run failed: no such folder",
                ExitCode: 0,
                Outcome: DaemonRunOutcome.NotStarted),
            result);
    }

    [Fact]
    public async Task A_Run_That_Fails_Is_Reported_As_Interrupted()
    {
        await using var daemon
            = TestDaemon.Start(
                (_,
                 output,
                 _,
                 _,
                 _) =>
                {
                    output.Write("written");

                    throw new InvalidOperationException("the run broke");
                });

        StringWriter output
            = new();

        var result
            = await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    output);

        Assert.Equal(
            DaemonRunOutcome.Interrupted,
            result.Outcome);

        Assert.Contains(
            "the run broke",
            result.Error);

        Assert.Equal(
            "written",
            output.ToString());
    }

    [Fact]
    public async Task A_Run_That_Is_Slow_To_Begin_Is_Waited_For()
    {
        // Once the client has said that it still waits, the daemon will do the run: however
        // long it takes to begin, the client must not start one of its own.
        await using var daemon
            = TestDaemon.Start(
                async (_,
                       _,
                       _,
                       started,
                       _) =>
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(3),
                        CancellationToken.None);

                    started();

                    return 5;
                });

        var result
            = await DaemonClient.FromExplicitPath(
                daemon.SocketPath,
                TimeSpan.FromSeconds(2))
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null);

        Assert.Equal(
            new DaemonRunResult(
                Error: null,
                ExitCode: 5,
                Outcome: DaemonRunOutcome.Completed),
            result);
    }

    [Fact]
    public async Task A_Run_That_Never_Says_It_Began_Still_Ends_As_Completed()
    {
        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 _,
                 _) => Task.FromResult(4));

        Assert.Equal(
            new DaemonRunResult(
                Error: null,
                ExitCode: 4,
                Outcome: DaemonRunOutcome.Completed),
            await daemon
                .Client
                .RunAsync(
                    RunRequest(),
                    TextWriter.Null,
                    TextWriter.Null));
    }

    [Fact]
    public async Task A_Run_Whose_Work_Does_Not_Yield_Leaves_The_Daemon_Answering()
    {
        // A cold load does not yield. Run on the thread that accepted the connection, it
        // kept the daemon from taking any other: a second client's ping was not answered,
        // so instead of the busy answer and its own run at once, it waited the response
        // timeout out and was told the daemon did not answer.
        using ManualResetEventSlim release
            = new(initialState: false);

        using ManualResetEventSlim working
            = new(initialState: false);

        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 _,
                 _) =>
                {
                    working.Set();

                    release.Wait(
                        DaemonTestWait.Hold,
                        CancellationToken.None);

                    return Task.FromResult(0);
                });

        // Several at once, so the one that takes the run is likely to have its request waiting
        // already when the daemon accepts it, and to be read without a pause.
        var runs
            = Enumerable.Range(
                0,
                4)
                .Select(
                    _ => daemon
                        .Client
                        .RunAsync(
                            RunRequest(),
                            TextWriter.Null,
                            TextWriter.Null))
                .ToList();

        Assert.True(
            working.Wait(DaemonTestWait.Ceiling),
            "a run should have started");

        var contact
            = await DaemonClient.FromExplicitPath(
                daemon.SocketPath,
                responseTimeout: DaemonTestWait.Ceiling)
                .ContactAsync(
                    new DaemonRequest(
                        Op: DaemonOp.Ping,
                        Workspace: null));

        // The run is held until the other three have had their answer. One that the daemon reads
        // after the run has ended is rightly served too, and a busy machine can hold a request
        // up that long. A daemon that did not answer the ping answers none of them either.
        try
        {
            var unanswered
                = runs.ToList();

            while (!contact.TimedOut
                && unanswered.Count > 1)
            {
                unanswered.Remove(
                    await Task.WhenAny(unanswered)
                        .WaitAsync(DaemonTestWait.Ceiling));
            }
        }
        finally
        {
            release.Set();
        }

        Assert.False(
            contact.TimedOut,
            contact
                .Response
                .Error);

        Assert.Single(
            await Task.WhenAll(runs),
            run => run.Outcome == DaemonRunOutcome.Completed);
    }

    [Fact]
    public async Task Any_Other_Word_Than_Go_Starts_No_Run()
    {
        var runs
            = 0;

        await using var daemon
            = TestDaemon.Start(
                (_,
                 _,
                 _,
                 _,
                 _) => Task.FromResult(
                     Interlocked.Increment(ref runs)));

        await using var client
            = await new UnixSocketDaemonTransportFactory()
                .CreateConnector(daemon.SocketPath)
                .ConnectAsync(CancellationToken.None);

        using StreamReader streamReader
            = new(
                client,
                leaveOpen: true);

        async Task SayAsync(
            DaemonRequest request)
            => await client.WriteAsync(
                System.Text.Encoding.UTF8
                    .GetBytes(
                        DaemonSerializer.SerializeRequest(request)
                            + "\n"));

        await SayAsync(RunRequest());

        Assert.Equal(
            DaemonStatus.Ready,
            DaemonSerializer.DeserializeResponse(
                await streamReader.ReadLineAsync())?.Status);

        await SayAsync(
            DaemonRequest.Control(DaemonOp.Ping));

        // The daemon ends the connection without a run.
        Assert.Null(
            await streamReader
                .ReadLineAsync()
                .WaitAsync(DaemonTestWait.Ceiling));

        Assert.Equal(
            0,
            Volatile.Read(ref runs));
    }

    private static DaemonRequest RunRequest()
        => new(
            Op: DaemonOp.Run,
            Workspace: null)
        {
            Arguments
                =
                [
                    "a.cs",
                    "b.cs",
                ],
            EnvironmentVariables = new Dictionary<string, string>(),
            Files
                =
                [
                    "/a.cs",
                    "/b.cs",
                ],
            WorkingDirectory = "/",
        };

    private sealed class LateListener(
        TimeSpan delay,
        IDaemonListener inner)
        : IDaemonListener
    {
        public async Task<Stream> AcceptAsync(
            CancellationToken cancellationToken)
        {
            var connection
                = await inner.AcceptAsync(cancellationToken);

            await Task.Delay(
                delay,
                cancellationToken);

            return connection;
        }

        public void Dispose()
            => inner.Dispose();

        public void Start()
            => inner.Start();
    }

    /// <summary>Unix sockets whose server takes each connection late.</summary>
    private sealed class LateTransportFactory(
        TimeSpan delay)
        : IDaemonTransportFactory
    {
        private readonly UnixSocketDaemonTransportFactory _inner
            = new();

        public IDaemonConnector CreateConnector(
            string endpoint)
            => _inner.CreateConnector(endpoint);

        public IDaemonListener CreateListener(
            string endpoint)
            => new LateListener(
                delay,
                _inner.CreateListener(endpoint));

        public Task<bool> IsListeningAsync(
            string endpoint,
            CancellationToken cancellationToken)
            => _inner.IsListeningAsync(
                endpoint,
                cancellationToken);
    }

    // Records each write with its stream, in the order the writes arrive.
    private sealed class RecordingWriter(
        string stream,
        List<string> writes)
        : StringWriter
    {
        public override void Write(
            string? value)
            => writes.Add($"{stream}:{value}");

        public override Task WriteAsync(
            ReadOnlyMemory<char> buffer,
            CancellationToken cancellationToken = default)
        {
            Write(buffer.ToString());

            return Task.CompletedTask;
        }
    }

    // A server on a socket of its own, serving runs with the given handler.
    private sealed class TestDaemon
        : IAsyncDisposable
    {
        private readonly string _folder;

        private readonly DaemonServer _server;

        private TestDaemon(
            string folder,
            string socketPath,
            DaemonServer server,
            CancellationTokenSource stop,
            Task running,
            DaemonClient client)
        {
            _folder
                = folder;

            SocketPath
                = socketPath;

            _server
                = server;

            Stop
                = stop;

            Server
                = running;

            Client
                = client;
        }

        public DaemonClient Client { get; }

        public Task Server { get; }

        public string SocketPath { get; }

        public CancellationTokenSource Stop { get; }

        public DaemonStopReason? StopReason
            => _server.StopReason;

        public async ValueTask DisposeAsync()
        {
            await Stop.CancelAsync();

            try
            {
                await Server.WaitAsync(DaemonTestWait.Ceiling);
            }
            catch (OperationCanceledException)
            {
                // Stopped.
            }

            _server.Dispose();

            Stop.Dispose();

            Directory.Delete(
                _folder,
                recursive: true);
        }

        public static TestDaemon Start(
            DaemonRunHandler? runHandler,
            TimeSpan? idleTimeout = null,
            IDaemonTransportFactory? transportFactory = null)
        {
            var folder
                = Directory.CreateTempSubdirectory("csf-run-")
                    .FullName;

            var socketPath
                = Path.Combine(
                    folder,
                    "test.sock");

            DaemonServer server
                = new(
                    idleTimeout: idleTimeout,
                    runHandler: runHandler,
                    socketPath: socketPath,
                    transportFactory: transportFactory,
                    workspaceRoot: folder);

            CancellationTokenSource stop
                = new();

            return new TestDaemon(
                folder,
                socketPath,
                server,
                stop,
                server.RunAsync(stop.Token),
                DaemonClient.FromExplicitPath(
                    socketPath,
                    DaemonTestWait.Ceiling));
        }
    }
}
