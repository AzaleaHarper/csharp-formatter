using Csf.Cli;
using Csf.Daemon;
using Spectre.Console.Testing;
using Xunit;

namespace Csf.Cli.Tests;

public class DaemonTuiUnitTests
{
    [Fact]
    public void TuiEventLog_RingBufferDropsOldestWhenFull()
    {
        TuiState tuiState
            = new();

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
            entries
                .Count);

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
    public void TuiRenderer_Disconnected_RendersDisconnectedBanner()
    {
        TestConsole testConsole
            = new();

        TuiSnapshot tuiSnapshot
            = new(
                Disconnected: true,
                EventLog: Array.Empty<TuiEventEntry>(),
                Evictions: null,
                HelpVisible: false,
                MaxSessions: null,
                OldestLoadedAt: null,
                SelectionIndex: 0,
                Sessions: Array.Empty<WorkspaceSessionInfo>(),
                VerifyMismatches: null,
                VerifySampled: null);

        var layout
            = TuiRenderer.BuildLayout(
                tuiSnapshot);

        testConsole
            .Write(
                layout);

        Assert.Contains(
            "DISCONNECTED",
            testConsole
                .Output);
    }

    [Fact]
    public void TuiRenderer_EmptyState_RendersNoWarmSessions()
    {
        TestConsole testConsole
            = new();

        TuiSnapshot tuiSnapshot
            = new(
                Disconnected: false,
                EventLog: Array.Empty<TuiEventEntry>(),
                Evictions: null,
                HelpVisible: false,
                MaxSessions: null,
                OldestLoadedAt: null,
                SelectionIndex: 0,
                Sessions: Array.Empty<WorkspaceSessionInfo>(),
                VerifyMismatches: null,
                VerifySampled: null);

        var layout
            = TuiRenderer.BuildLayout(
                tuiSnapshot);

        testConsole
            .Write(
                layout);

        var output
            = testConsole
                .Output;

        Assert.Contains(
            "no warm sessions",
            output);

        Assert.Contains(
            "csf daemon",
            output);
    }

    [Fact]
    public void TuiState_SelectionClampsWhenSessionsShrink()
    {
        TuiState tuiState
            = new();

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

    private static WorkspaceSessionInfo MakeInfo(
        string workspaceRoot)
        => new(
            LastAcquiredAt: null,
            LeaseCount: 0,
            LoadedAt: "2026-05-31T00:00:00+00:00",
            MarkedForEviction: false,
            TrackedFileCount: 0,
            WorkspaceRoot: workspaceRoot);

    [Fact]
    public void TuiState_SelectionMovesWithinBounds()
    {
        TuiState tuiState
            = new();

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
    public void TuiState_UpdateFromPing_PopulatesHeaderFields()
    {
        TuiState tuiState
            = new();

        DaemonResponse daemonResponse
            = new(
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
                daemonResponse);

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert.Equal(
            42,
            tuiSnapshot
                .Evictions);

        Assert.Equal(
            16,
            tuiSnapshot
                .MaxSessions);

        Assert.Equal(
            "2026-05-31T00:00:00+00:00",
            tuiSnapshot
                .OldestLoadedAt);

        Assert.Equal(
            3,
            tuiSnapshot
                .VerifyMismatches);

        Assert.Equal(
            127,
            tuiSnapshot
                .VerifySampled);
    }
}
