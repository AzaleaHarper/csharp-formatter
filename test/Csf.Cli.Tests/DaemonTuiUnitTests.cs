using Csf.Daemon;
using Spectre.Console;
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
            i
                < TuiEventLog.Capacity + 1;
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

        Assert
            .Equal(
                TuiEventLog.Capacity,
                entries.Count);

        // The first-added entry should have been dropped.
        Assert
            .DoesNotContain(
                entries,
                entry => entry.Summary == "i=0");

        // The last-added entry should be present.
        Assert
            .Contains(
                entries,
                entry =>
                    entry.Summary == $"i={TuiEventLog.Capacity}");
    }

    [Fact]
    public async Task TuiKeyHandler_EscapeAndJTogether_InTheAddDialog_CancelsAndMovesTheSelection()
    {
        // The key after Escape goes to the main view: Alt+j cancels the dialog and selects
        // the next session, and the TUI goes on.
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                [
                    Session(
                        "/ws/one"),
                    Session(
                        "/ws/two"),
                ]);

        QueuedKeyReader queuedKeyReader
            = new(
                new ConsoleKeyInfo(
                    'j',
                    ConsoleKey.J,
                    alt: true,
                    control: false,
                    shift: false));

        TuiKeyHandler tuiKeyHandler
            = new(
                DaemonClient
                    .FromExplicitPath(
                        "/nonexistent/csf-unit-test.sock"),
                queuedKeyReader,
                () =>
                    {
                    },
                tuiState);

        var shouldContinue
            = await tuiKeyHandler
                .HandleKeyAsync(
                    new ConsoleKeyInfo(
                        'a',
                        ConsoleKey.A,
                        alt: false,
                        control: false,
                        shift: false),
                    CancellationToken.None);

        var snapshot
            = tuiState
                .Snapshot();

        Assert
            .True(
                shouldContinue);

        Assert
            .False(
                snapshot.AddModalVisible);

        Assert
            .Equal(
                1,
                snapshot.SelectionIndex);
    }

    private static WorkspaceSessionInfo Session(
        string workspaceRoot)
        => new(
            LastAcquiredAt: null,
            LeaseCount: 0,
            LoadedAt: null,
            MarkedForEviction: false,
            TrackedFileCount: 0,
            WorkspaceRoot: workspaceRoot);

    [Fact]
    public async Task TuiKeyHandler_EscapeAndQTogether_InTheAddDialog_CancelsAndQuits()
    {
        // In the dialog the pair used to type a `q` into the path. It cancels the dialog and
        // quits, as the two keys pressed apart do; no add request is made.
        TuiState tuiState
            = new();

        QueuedKeyReader queuedKeyReader
            = new(
                Printable(
                    '/'),
                Printable(
                    'w'),
                new ConsoleKeyInfo(
                    'q',
                    ConsoleKey.Q,
                    alt: true,
                    control: false,
                    shift: false));

        TuiKeyHandler tuiKeyHandler
            = new(
                DaemonClient
                    .FromExplicitPath(
                        "/nonexistent/csf-unit-test.sock"),
                queuedKeyReader,
                () =>
                    {
                    },
                tuiState);

        var shouldContinue
            = await tuiKeyHandler
                .HandleKeyAsync(
                    new ConsoleKeyInfo(
                        'a',
                        ConsoleKey.A,
                        alt: false,
                        control: false,
                        shift: false),
                    CancellationToken.None);

        var snapshot
            = tuiState
                .Snapshot();

        Assert
            .False(
                shouldContinue);

        Assert
            .False(
                snapshot.AddModalVisible);

        Assert
            .Empty(
                snapshot.EventLog);
    }

    // The queued IKeyReader double the IKeyReader seam was introduced for:
    // hands the input loop a scripted sequence of keystrokes with no PTY.
    [Fact]
    public async Task TuiKeyHandler_EscapeAndQTogether_InTheMainView_Quits()
    {
        // Escape followed at once by `q` reaches the console as Alt+q; in the main view
        // Escape quits, so the pair quits (it used to fall through and do nothing).
        TuiKeyHandler tuiKeyHandler
            = new(
                DaemonClient
                    .FromExplicitPath(
                        "/nonexistent/csf-unit-test.sock"),
                new QueuedKeyReader(),
                () =>
                    {
                    },
                new TuiState());

        var shouldContinue
            = await tuiKeyHandler
                .HandleKeyAsync(
                    new ConsoleKeyInfo(
                        'q',
                        ConsoleKey.Q,
                        alt: true,
                        control: false,
                        shift: false),
                    CancellationToken.None);

        Assert
            .False(
                shouldContinue);
    }

    // In-process coverage for the add-workspace modal's character-capture loop
    // (TuiKeyHandler.HandleAddAsync), driven through the IKeyReader seam instead
    // of a real PTY. Isolates the modal STATE MACHINE from console/PTY reading:
    // if this passes while the PTY integration test fails, the bug is in the
    // console layer, not the modal logic. Esc (not Enter) ends the loop so no
    // DaemonClient round-trip is needed.
    [Fact]
    public async Task TuiKeyHandler_TypePrintableChars_CapturesModalInput()
    {
        TuiState tuiState
            = new();

        QueuedKeyReader queuedKeyReader
            = new(
                Printable(
                    '/'),
                Printable(
                    'w'),
                Printable(
                    's'),
                new ConsoleKeyInfo(
                    '\x1b',
                    ConsoleKey.Escape,
                    alt: false,
                    control: false,
                    shift: false));

        TuiKeyHandler tuiKeyHandler
            = new(
                DaemonClient
                    .FromExplicitPath(
                        "/nonexistent/csf-unit-test.sock"),
                queuedKeyReader,
                () =>
                    {
                    },
                tuiState);

        await tuiKeyHandler
            .HandleKeyAsync(
                new ConsoleKeyInfo(
                    'a',
                    ConsoleKey.A,
                    alt: false,
                    control: false,
                    shift: false),
                CancellationToken.None);

        Assert
            .Equal(
                "/ws",
                tuiState.GetAddModalInput());
    }

    // A printable keystroke as the *nix PTY path delivers it: Key unmapped
    // (default), the character carried in KeyChar (cf. TuiKeyHandler's
    // KeyChar-first dispatch for non-conpty terminals).
    private static ConsoleKeyInfo Printable(
        char keyChar)
        => new(
            keyChar,
            default,
            alt: false,
            control: false,
            shift: false);

    [Fact]
    public void TuiRenderer_AddModalVisible_RendersAddModalPanel()
    {
        TestConsole testConsole
            = new();

        TuiSnapshot tuiSnapshot
            = new(
                AddModalInput: "/tmp/ws",
                AddModalVisible: true,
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
            = TuiRenderer
                .BuildLayout(
                    tuiSnapshot,
                    height: 40);

        testConsole
            .Write(
                layout);

        var output
            = testConsole
                .Output;

        Assert
            .Contains(
                "Add workspace",
                output);

        Assert
            .Contains(
                "/tmp/ws",
                output);

        Assert
            .Contains(
                "Workspace root",
                output);
    }

    [Fact]
    public void TuiRenderer_Disconnected_RendersDisconnectedBanner()
    {
        TestConsole testConsole
            = new();

        TuiSnapshot tuiSnapshot
            = new(
                AddModalInput: "",
                AddModalVisible: false,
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
            = TuiRenderer
                .BuildLayout(
                    tuiSnapshot,
                    height: 40);

        testConsole
            .Write(
                layout);

        Assert
            .Contains(
                "DISCONNECTED",
                testConsole.Output);
    }

    [Fact]
    public void TuiRenderer_Disconnected_UsesTokyoDarkErrorColor()
    {
        TestConsole testConsole
            = new();

        testConsole
            .Profile
            .Capabilities
            .Ansi
            = true;

        testConsole
            .Profile
            .Capabilities
            .ColorSystem
            = ColorSystem.TrueColor;

        testConsole
            .EmitAnsiSequences();

        TuiSnapshot tuiSnapshot
            = new(
                AddModalInput: "",
                AddModalVisible: false,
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
            = TuiRenderer
                .BuildLayout(
                    tuiSnapshot,
                    height: 40);

        testConsole
            .Write(
                layout);

        // Tokyo Night error red is #f7768e → ANSI true-color RGB 247;118;142.
        Assert
            .Contains(
                AnsiForeground(
                    0x8e,
                    0x76,
                    0xf7),
                testConsole.Output);
    }

    [Fact]
    public void TuiRenderer_EmptyState_RendersNoWarmSessions()
    {
        TestConsole testConsole
            = new();

        TuiSnapshot tuiSnapshot
            = new(
                AddModalInput: "",
                AddModalVisible: false,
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
            = TuiRenderer
                .BuildLayout(
                    tuiSnapshot,
                    height: 40);

        testConsole
            .Write(
                layout);

        var output
            = testConsole
                .Output;

        Assert
            .Contains(
                "no warm sessions",
                output);

        Assert
            .Contains(
                "csf daemon",
                output);
    }

    [Fact]
    public void TuiRenderer_EventLog_StatusColorReflectsStatusValue()
    {
        TestConsole testConsole
            = new();

        testConsole
            .Profile
            .Capabilities
            .Ansi
            = true;

        testConsole
            .Profile
            .Capabilities
            .ColorSystem
            = ColorSystem.TrueColor;

        testConsole
            .EmitAnsiSequences();

        DateTimeOffset dateTimeOffset
            = new(
                day: 31,
                hour: 12,
                minute: 0,
                month: 5,
                offset: TimeSpan.Zero,
                second: 0,
                year: 2026);

        TuiEventEntry[] entries =
        [
            new(
                Op: "add-workspace /a",
                Status: "ok",
                Summary: "loadedAt=x",
                Timestamp: dateTimeOffset),
            new(
                Op: "remove-workspace /b",
                Status: "errored",
                Summary: "boom",
                Timestamp: dateTimeOffset),
            new(
                Op: "reload",
                Status: "skipped",
                Summary: "no session selected",
                Timestamp: dateTimeOffset),
        ];

        TuiSnapshot tuiSnapshot
            = new(
                AddModalInput: "",
                AddModalVisible: false,
                Disconnected: false,
                EventLog: entries,
                Evictions: null,
                HelpVisible: false,
                MaxSessions: null,
                OldestLoadedAt: null,
                SelectionIndex: 0,
                Sessions: Array.Empty<WorkspaceSessionInfo>(),
                VerifyMismatches: null,
                VerifySampled: null);

        var layout
            = TuiRenderer
                .BuildLayout(
                    tuiSnapshot,
                    height: 40);

        testConsole
            .Write(
                layout);

        var output
            = testConsole
                .Output;

        // Tokyo Night green #9ece6a → 158;206;106 — ok
        Assert
            .Contains(
                AnsiForeground(
                    0x6a,
                    0xce,
                    0x9e),
                output);

        // Tokyo Night red #f7768e → 247;118;142 — errored
        Assert
            .Contains(
                AnsiForeground(
                    0x8e,
                    0x76,
                    0xf7),
                output);

        // Tokyo Night yellow #e0af68 → 224;175;104 — skipped
        Assert
            .Contains(
                AnsiForeground(
                    0x68,
                    0xaf,
                    0xe0),
                output);
    }

    private static string AnsiForeground(
        byte b,
        byte g,
        byte r)
        => $"\x1b[38;2;{r};{g};{b}m";

    [Fact]
    public void TuiRenderer_FewerRowsThanTheMinimum_SaysWhatItNeeds()
    {
        TestConsole testConsole
            = new();

        testConsole
            .Profile
            .Height
            = 8;

        testConsole
            .Write(
                TuiRenderer
                    .BuildLayout(
                        EmptySnapshot(),
                        height: 8));

        Assert
            .Contains(
                "the terminal has 8 rows, 11 are needed",
                testConsole.Output);

        Assert
            .DoesNotContain(
                "Workspace",
                testConsole.Output);
    }

    [Fact]
    public void TuiRenderer_FourteenRows_KeepsHeaderAndTable()
    {
        // The fixed 12-row event log used to leave a 14-row terminal with no header and no
        // table; the log shrinks first, down to 3 rows.
        TestConsole testConsole
            = new();

        testConsole
            .Profile
            .Height
            = 14;

        testConsole
            .Write(
                TuiRenderer
                    .BuildLayout(
                        EmptySnapshot(),
                        height: 14));

        Assert
            .Contains(
                "csf daemon",
                testConsole.Output);

        Assert
            .Contains(
                "Workspace",
                testConsole.Output);

        Assert
            .Contains(
                "(no warm sessions)",
                testConsole.Output);

        Assert
            .Contains(
                "Event log",
                testConsole.Output);
    }

    private static TuiSnapshot EmptySnapshot()
        => new(
            AddModalInput: "",
            AddModalVisible: false,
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

    [Fact]
    public void TuiRenderer_TallTerminal_KeepsTheFullEventLog()
    {
        TestConsole testConsole
            = new();

        testConsole
            .Profile
            .Height
            = 40;

        TuiState tuiState
            = new();

        for (
            var i = 0;
            i < 12;
            i++)
        {
            tuiState
                .AddEvent(
                    new TuiEventEntry(
                        Op: $"reload /ws/{i}",
                        Status: "ok",
                        Summary: "",
                        Timestamp: DateTimeOffset.UtcNow));
        }

        testConsole
            .Write(
                TuiRenderer
                    .BuildLayout(
                        tuiState.Snapshot(),
                        height: 40));

        // All 12 rows fit a 12-row log (10 lines inside the panel's frame at least).
        Assert
            .True(
                Enumerable
                    .Range(
                        2,
                        10)
                    .All(
                        i =>
                            testConsole
                                .Output
                                .Contains(
                                    $"reload /ws/{i}")),
                testConsole.Output);
    }

    [Fact]
    public void TuiState_OpenAddModal_SetsVisibleAndEmptyInput()
    {
        TuiState tuiState
            = new();

        tuiState
            .SetAddModalInput(
                "stale");

        tuiState
            .OpenAddModal();

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .True(
                tuiSnapshot.AddModalVisible);

        Assert
            .Equal(
                "",
                tuiSnapshot.AddModalInput);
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

        Assert
            .Equal(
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

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);
    }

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

        Assert
            .Equal(
                2,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        tuiState
            .SelectDown();

        // Clamped at sessions.Count - 1.
        Assert
            .Equal(
                2,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        tuiState
            .SelectUp();

        Assert
            .Equal(
                1,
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
    public void TuiState_SetAddModalInput_UpdatesSnapshot()
    {
        TuiState tuiState
            = new();

        tuiState
            .OpenAddModal();

        tuiState
            .SetAddModalInput(
                "/tmp/ws");

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .Equal(
                "/tmp/ws",
                tuiSnapshot.AddModalInput);

        Assert
            .True(
                tuiSnapshot.AddModalVisible);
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
                Identity: null,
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

        Assert
            .Equal(
                42,
                tuiSnapshot.Evictions);

        Assert
            .Equal(
                16,
                tuiSnapshot.MaxSessions);

        Assert
            .Equal(
                "2026-05-31T00:00:00+00:00",
                tuiSnapshot.OldestLoadedAt);

        Assert
            .Equal(
                3,
                tuiSnapshot.VerifyMismatches);

        Assert
            .Equal(
                127,
                tuiSnapshot.VerifySampled);
    }

    private sealed class QueuedKeyReader
        : IKeyReader
    {
        private readonly Queue<ConsoleKeyInfo> _keys;

        public QueuedKeyReader(
            params ConsoleKeyInfo[] keys)
            => _keys = new Queue<ConsoleKeyInfo>(keys);

        public Task<ConsoleKeyInfo> ReadKeyAsync(
            CancellationToken cancellationToken)
            => Task
                .FromResult(
                    _keys.Dequeue());
    }
}
