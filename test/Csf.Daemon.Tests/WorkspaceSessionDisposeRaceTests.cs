using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Disposing a session while other threads invalidate it or read its telemetry must never throw: the pool
/// evicts an idle session on the timer thread while a ping or a watcher callback may be
/// entering the state lock. A lock disposed under a reader throws
/// <see cref="SynchronizationLockException"/> from <c>Dispose</c>.
/// </summary>
public class WorkspaceSessionDisposeRaceTests
{
    private const int Readers
        = 4;

    private const int Rounds
        = 300;

    [Fact]
    public void Dispose_Never_Throws_While_Writers_And_Readers_Race_It()
    {
        for (
            var round = 0;
            round < Rounds;
            round++)
        {
            WorkspaceSession session
                = new(
                    "/nonexistent/race.sln",
                    [
                        "/nonexistent/A.cs"
                    ]);

            using Barrier everyoneRunning
                = new(
                    Readers + 1);

            var readers
                = new Thread[Readers];

            for (
                var i = 0;
                i < Readers;
                i++)
            {
                readers[i]
                    = new Thread(
                        () =>
                            {
                                everyoneRunning
                                    .SignalAndWait();

                                while (!session
                                    .IsDisposedForTesting)
                                {
                                    try
                                    {
                                        session
                                            .Invalidate();

                                        _
                                            = session
                                                .LastSnapshotOrNull;
                                    }
                                    catch (ObjectDisposedException)
                                    {
                                        // Invalidate after Dispose is the documented refusal.
                                        return;
                                    }
                                }
                            });

                readers[i]
                    .Start();
            }

            everyoneRunning
                .SignalAndWait();

            Thread
                .SpinWait(
                    round * 50);

            var disposing
                = Record
                    .Exception(
                        session
                            .Dispose);

            foreach (var reader in readers)
            {
                reader
                    .Join();
            }

            Assert
                .Null(
                    disposing);
        }
    }
}
