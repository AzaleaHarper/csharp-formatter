using Csf.Daemon;
using Spectre.Console;

namespace Csf.Cli;

/// <summary>
/// Composition root for <c>csf daemon --tui</c>. Connects to the running daemon
/// (auto-spawn if needed), starts a Spectre.Console <see cref="LiveDisplay"/>
/// rendering the <see cref="TuiRenderer"/> layout, runs a background poll task
/// (1 s tick) that refreshes the table and header from <c>op:list-sessions</c> +
/// <c>op:ping</c>, and a foreground key-loop that dispatches vim keys via
/// <see cref="TuiKeyHandler"/>. Returns <c>0</c> on quit, <c>1</c> on initial
/// connect failure.
/// </summary>
public static class DaemonTuiCommand
{
    /// <summary>What quitting prints when the poll loop ignored its cancellation.</summary>
    internal const string PollLoopDidNotStopMessage
        = "csf tui: the poll loop did not stop when asked";

    // The input loop's answer when the live display must be rebuilt for a new terminal size.
    private const int RestartForResize
        = -1;

    /// <summary>How long quitting waits for the poll loop after cancelling it.</summary>
    private static readonly TimeSpan PollLoopStopGrace
        = TimeSpan
            .FromSeconds(
                2);

    public static async Task<int> RunAsync(
        CancellationToken cancellationToken)
    {
        // The TUI needs a terminal at both ends: the keys come from stdin (Console.ReadKey
        // aborts the process when stdin is not one) and the screen goes to stdout (escape
        // codes into a pipe or a file are noise). Checked before anything is spawned, so
        // `csf tui < /dev/null` and `csf tui | cat` leave no daemon behind.
        if (Console.IsInputRedirected
            || Console.IsOutputRedirected)
        {
            Console
                .Error
                .WriteLine(
                    "csf tui: an interactive terminal is needed (stdin and stdout must be a TTY).");

            return 2;
        }

        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn
                    .TryConnectOrSpawnAsync(
                        cancellationToken: cancellationToken,
                        spawnTarget: DaemonSpawnTarget.Self());
        }
        catch (InvalidOperationException exception)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon unavailable: {exception
                        .Message}",
                    cancellationToken);

            return 1;
        }

        using var cancellationTokenSource
            = CancellationTokenSource
                .CreateLinkedTokenSource(
                    cancellationToken);

        Console.CancelKeyPress
            += (sender, args) =>
                {
                    args
                        .Cancel
                        = true;

                    cancellationTokenSource
                        .Cancel();
                };

        TuiState tuiState
            = new();

        ConsoleKeyReader consoleKeyReader
            = new();

        return await RunLiveAsync(
            daemonClient,
            consoleKeyReader,
            tuiState,
            cancellationTokenSource.Token);
    }

    private static async Task<int> RunLiveAsync(
        DaemonClient daemonClient,
        IKeyReader keyReader,
        TuiState tuiState,
        CancellationToken cancellationToken)
    {
        // A live display pads every line to the widest frame it has shown, so after the
        // window shrinks the old width stays on screen. The display is therefore rebuilt
        // when the size changes: the poll loop notices, the input loop returns
        // RestartForResize, the screen is cleared and a fresh display starts.
        while (true)
        {
            var result
                = await RunLiveOnceAsync(
                    daemonClient,
                    keyReader,
                    tuiState,
                    cancellationToken);

            if (result != RestartForResize)
            {
                return result;
            }

            AnsiConsole.Clear();
        }
    }

    private static async Task<int> RunLiveOnceAsync(
        DaemonClient daemonClient,
        IKeyReader keyReader,
        TuiState tuiState,
        CancellationToken cancellationToken)
    {
        var liveDisplay
            = AnsiConsole
                .Live(
                    BuildLayout(
                        tuiState))
                .AutoClear(
                    true)
                .Overflow(
                    VerticalOverflow.Crop);

        return await liveDisplay
            .StartAsync(
                async liveDisplayContext =>
                    {
                        void Refresh()
                            => RefreshDisplay(liveDisplayContext, tuiState);

                        TuiKeyHandler tuiKeyHandler
                            = new(
                                daemonClient,
                                keyReader,
                                Refresh,
                                tuiState);

                        // The poll loop ends with the input loop: its next tick is cancelled,
                        // not waited for. Quitting used to wait the whole 2 s grace below (the
                        // loop was never told to stop); it takes the key's round trip now.
                        using var pollCancellation
                            = CancellationTokenSource
                                .CreateLinkedTokenSource(
                                    cancellationToken);

                        // Cancelled by the poll loop when the terminal size changes.
                        using var resizeCancellation
                            = CancellationTokenSource
                                .CreateLinkedTokenSource(
                                    cancellationToken);

                        var task
                            = RunPollLoopAsync(
                                daemonClient,
                                liveDisplayContext,
                                resizeCancellation,
                                tuiState,
                                pollCancellation.Token);

                        var inputResult
                            = await RunInputLoopAsync(
                                tuiKeyHandler,
                                keyReader,
                                liveDisplayContext,
                                tuiState,
                                resizeCancellation.Token);

                        if (inputResult == 0
                            && resizeCancellation
                                .IsCancellationRequested
                            && !cancellationToken
                                .IsCancellationRequested)
                        {
                            inputResult
                                = RestartForResize;
                        }

                        pollCancellation
                            .Cancel();

                        try
                        {
                            await task
                                .WaitAsync(
                                    PollLoopStopGrace);
                        }
                        catch
                        {
                            // Best-effort shutdown: the display is going anyway, but a poll loop
                            // that outlives its cancellation is a defect worth a line.
                            Console
                                .Error
                                .WriteLine(
                                    PollLoopDidNotStopMessage);
                        }

                        return inputResult;
                    });
    }

    private static async Task RunPollLoopAsync(
        DaemonClient daemonClient,
        LiveDisplayContext liveDisplayContext,
        CancellationTokenSource resizeCancellation,
        TuiState tuiState,
        CancellationToken cancellationToken)
    {
        var width
            = AnsiConsole
                .Profile
                .Width;

        var height
            = AnsiConsole
                .Profile
                .Height;

        while (!cancellationToken
            .IsCancellationRequested)
        {
            if (AnsiConsole.Profile.Width != width
                || AnsiConsole.Profile.Height != height)
            {
                resizeCancellation
                    .Cancel();

                return;
            }

            try
            {
                var listResponse
                    = await daemonClient
                        .SendAsync(
                            DaemonRequest
                                .Control(
                                    DaemonOp.ListSessions),
                            cancellationToken);

                var pingResponse
                    = await daemonClient
                        .SendAsync(
                            DaemonRequest
                                .Control(
                                    DaemonOp.Ping),
                            cancellationToken);

                // Cancelled while a request was in flight: the display is about to go.
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (listResponse.Status == DaemonStatus.Errored
                    || pingResponse.Status == DaemonStatus.Errored)
                {
                    tuiState
                        .SetDisconnected(
                            true);
                }
                else
                {
                    tuiState
                        .SetDisconnected(
                            false);

                    tuiState
                        .UpdateFromList(
                            listResponse.Sessions);

                    tuiState
                        .UpdateFromPing(
                            pingResponse);
                }

                RefreshDisplay(
                    liveDisplayContext,
                    tuiState);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                tuiState
                    .SetDisconnected(
                        true);

                RefreshDisplay(
                    liveDisplayContext,
                    tuiState);
            }

            try
            {
                await Task
                    .Delay(
                        TimeSpan
                            .FromSeconds(
                                1),
                        cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static async Task<int> RunInputLoopAsync(
        TuiKeyHandler keyHandler,
        IKeyReader keyReader,
        LiveDisplayContext liveDisplayContext,
        TuiState tuiState,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken
            .IsCancellationRequested)
        {
            ConsoleKeyInfo consoleKeyInfo;

            try
            {
                consoleKeyInfo
                    = await keyReader
                        .ReadKeyAsync(
                            cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return 0;
            }

            bool shouldContinue;

            try
            {
                shouldContinue
                    = await keyHandler
                        .HandleKeyAsync(
                            consoleKeyInfo,
                            cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Ctrl-C arrived mid-action (e.g. inside the modal `a` prompt
                // or an in-flight op:add round-trip). Exit cleanly with 0.
                return 0;
            }

            RefreshDisplay(
                liveDisplayContext,
                tuiState);

            if (!shouldContinue)
            {
                return 0;
            }
        }

        return 0;
    }

    private static void RefreshDisplay(
        LiveDisplayContext liveDisplayContext,
        TuiState tuiState)
        => liveDisplayContext
            .UpdateTarget(
                BuildLayout(
                    tuiState));

    private static Spectre.Console.Layout BuildLayout(
        TuiState tuiState)
        => TuiRenderer
            .BuildLayout(
                tuiState.Snapshot(),
                AnsiConsole
                    .Profile
                    .Height);
}
