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
    public static async Task<int> RunAsync(
        CancellationToken cancellationToken)
    {
        DaemonClient daemonClient;

        try
        {
            daemonClient
                = await DaemonAutoSpawn.TryConnectOrSpawnAsync(
                    cancellationToken: cancellationToken,
                    csfExecutablePath: ResolveSelfExecutablePath());
        }
        catch (InvalidOperationException exception)
        {
            await Console
                .Error
                .WriteLineAsync(
                    $"csf: daemon not running and auto-spawn failed: {exception
                        .Message}");

            return 1;
        }

        using var shutdownTokenSource
            = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        Console.CancelKeyPress
            += (sender, args) =>
                {
                    args
                        .Cancel
                        = true;

                    shutdownTokenSource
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
            shutdownTokenSource
                .Token);
    }

    private static string ResolveSelfExecutablePath()
        => Environment.ProcessPath ?? throw new InvalidOperationException("""Could not resolve the running csf executable path (Environment.ProcessPath is null).""");

    private static void RefreshDisplay(
        LiveDisplayContext liveDisplayContext,
        TuiState tuiState)
        => liveDisplayContext
            .UpdateTarget(
                TuiRenderer.BuildLayout(
                    tuiState
                        .Snapshot()));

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
            ConsoleKeyInfo keyInfo;

            try
            {
                keyInfo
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
                            keyInfo,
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

    private static async Task<int> RunLiveAsync(
        DaemonClient daemonClient,
        IKeyReader keyReader,
        TuiState tuiState,
        CancellationToken cancellationToken)
    {
        var liveDisplay
            = AnsiConsole
                .Live(
                    TuiRenderer.BuildLayout(
                        tuiState
                            .Snapshot()))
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

                        var pollTask
                            = RunPollLoopAsync(
                                daemonClient,
                                liveDisplayContext,
                                tuiState,
                                cancellationToken);

                        var inputResult
                            = await RunInputLoopAsync(
                                tuiKeyHandler,
                                keyReader,
                                liveDisplayContext,
                                tuiState,
                                cancellationToken);

                        try
                        {
                            await pollTask
                                .WaitAsync(
                                    TimeSpan.FromSeconds(
                                        2));
                        }
                        catch
                        {
                            // Best-effort shutdown.

                        }

                        return inputResult;
                    });
    }

    private static async Task RunPollLoopAsync(
        DaemonClient daemonClient,
        LiveDisplayContext liveDisplayContext,
        TuiState tuiState,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken
            .IsCancellationRequested)
        {
            try
            {
                var listResponse
                    = await daemonClient
                        .SendAsync(
                            new DaemonRequest(
                                Check: false,
                                Op: DaemonOp.ListSessions,
                                Path: null,
                                Workspace: null),
                            cancellationToken);

                var pingResponse
                    = await daemonClient
                        .SendAsync(
                            new DaemonRequest(
                                Check: false,
                                Op: DaemonOp.Ping,
                                Path: null,
                                Workspace: null),
                            cancellationToken);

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
                            listResponse
                                .Sessions);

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
                tuiState
                    .SetDisconnected(
                        true);

                RefreshDisplay(
                    liveDisplayContext,
                    tuiState);
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(
                        1),
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
