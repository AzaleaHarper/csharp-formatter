using Csf.Cli;
using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

public class DaemonTuiUnitTests
{
    [Fact]
    public void TuiState_SelectionMovesWithinBounds()
    {
        var tuiState
            = new TuiState();

        tuiState
            .UpdateFromList(
                [
                    MakeInfo(
                        "a"),
                    MakeInfo(
                        "b"),
                    MakeInfo(
                        "c"),
                ]);

        tuiState
            .SelectDown();

        tuiState
            .SelectDown();

        Assert.Equal(
            2,
            tuiState
                .Snapshot()
                .SelectionIndex);

        tuiState
            .SelectDown();

        // Clamped at sessions.Count - 1.
        Assert.Equal(
            2,
            tuiState
                .Snapshot()
                .SelectionIndex);

        tuiState
            .SelectUp();

        Assert.Equal(
            1,
            tuiState
                .Snapshot()
                .SelectionIndex);
    }

    [Fact]
    public void TuiState_SelectionClampsWhenSessionsShrink()
    {
        var tuiState
            = new TuiState();

        tuiState
            .UpdateFromList(
                [
                    MakeInfo(
                        "a"),
                    MakeInfo(
                        "b"),
                    MakeInfo(
                        "c"),
                ]);

        tuiState
            .SelectLast();

        Assert.Equal(
            2,
            tuiState
                .Snapshot()
                .SelectionIndex);

        // Sessions shrink to 1; selection should clamp.
        tuiState
            .UpdateFromList(
                [
                    MakeInfo(
                        "a"),
                ]);

        Assert.Equal(
            0,
            tuiState
                .Snapshot()
                .SelectionIndex);
    }

    [Fact]
    public void TuiEventLog_RingBufferDropsOldestWhenFull()
    {
        var tuiState
            = new TuiState();

        for (
            var i = 0;
            i < TuiEventLog.Capacity + 1;
            i++)
        {
            tuiState
                .AddEvent(
                    new TuiEventEntry(
                        Op: "list-sessions",
                        Status: "ok",
                        Summary: $"i={i}",
                        Timestamp: DateTimeOffset.UtcNow));
        }

        var entries
            = tuiState
                .Snapshot()
                .EventLog;

        Assert.Equal(
            TuiEventLog.Capacity,
            entries.Count);

        // The first-added entry should have been dropped.
        Assert.DoesNotContain(
            entries,
            entry => entry.Summary == "i=0");

        // The last-added entry should be present.
        Assert.Contains(
            entries,
            entry => entry.Summary == $"i={TuiEventLog.Capacity}");
    }

    [Fact]
    public void TuiState_UpdateFromPing_PopulatesHeaderFields()
    {
        var tuiState
            = new TuiState();

        var pingResponse
            = new DaemonResponse(
                Deferred: null,
                EndOfLine: null,
                Error: null,
                Evictions: 42,
                Files: null,
                InsertFinalNewline: null,
                LoadedAt: "2026-05-31T00:00:00+00:00",
                MaxSessions: 16,
                Sessions: null,
                Status: DaemonStatus.Ok,
                Text: null,
                Utf8Bom: null,
                VerifyMismatches: 3,
                VerifySampled: 127,
                Workspace: null);

        tuiState
            .UpdateFromPing(
                pingResponse);

        var snapshot
            = tuiState
                .Snapshot();

        Assert.Equal(
            42,
            snapshot
                .Evictions);

        Assert.Equal(
            16,
            snapshot
                .MaxSessions);

        Assert.Equal(
            "2026-05-31T00:00:00+00:00",
            snapshot
                .OldestLoadedAt);

        Assert.Equal(
            3,
            snapshot
                .VerifyMismatches);

        Assert.Equal(
            127,
            snapshot
                .VerifySampled);
    }

    private static WorkspaceSessionInfo MakeInfo(
        string workspaceRoot)
        => new(
            LastAcquiredAt: null,
            LeaseCount: 0,
            LoadedAt: "2026-05-31T00:00:00+00:00",
            MarkedForEviction: false,
            TrackedFileCount: 0,
            WorkspaceRoot: workspaceRoot);
}
