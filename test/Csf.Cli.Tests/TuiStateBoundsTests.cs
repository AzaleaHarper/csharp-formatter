using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Selection bounds, help and disconnected flags, and the add modal of
/// <see cref="TuiState"/>, read back through <see cref="TuiState.Snapshot"/>
/// and <see cref="TuiState.TryGetSelectedWorkspaceRoot"/>.
/// </summary>
public class TuiStateBoundsTests
{
    // Observed: CloseAddModal only sets the visible flag to false; the text typed into the
    // modal stays in the state (Snapshot().AddModalInput and GetAddModalInput() both still
    // return "/tmp/ws"). Only OpenAddModal clears it, so a stale value is never shown but is
    // never cleared on close either.
    [Fact]
    public void CloseAddModal_HidesModalAndLeavesSelectionAlone()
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
                ]);

        tuiState
            .SelectLast();

        tuiState
            .OpenAddModal();

        tuiState
            .SetAddModalInput(
                "/tmp/ws");

        tuiState
            .CloseAddModal();

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .False(
                tuiSnapshot
                    .AddModalVisible);

        Assert
            .Equal(
                1,
                tuiSnapshot
                    .SelectionIndex);

        Assert
            .Equal(
                "b",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void CloseAddModal_WhenNeverOpened_IsHarmless()
    {
        TuiState tuiState
            = new();

        tuiState
            .CloseAddModal();

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .False(
                tuiSnapshot
                    .AddModalVisible);

        Assert
            .Equal(
                "",
                tuiSnapshot
                    .AddModalInput);
    }

    [Fact]
    public void ReopenAddModal_DiscardsTextTypedLastTime()
    {
        TuiState tuiState
            = new();

        tuiState
            .OpenAddModal();

        tuiState
            .SetAddModalInput(
                "/tmp/ws");

        tuiState
            .CloseAddModal();

        tuiState
            .OpenAddModal();

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .True(
                tuiSnapshot
                    .AddModalVisible);

        Assert
            .Equal(
                "",
                tuiSnapshot
                    .AddModalInput);
    }

    [Fact]
    public void SelectFirst_AfterSelectLast_ReturnsToFirstRoot()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    5));

        tuiState
            .SelectLast();

        tuiState
            .SelectFirst();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Equal(
                "/ws/0",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectFirst_OnEmptyList_StaysAtZeroWithNoRoot()
    {
        TuiState tuiState
            = new();

        tuiState
            .SelectFirst();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Null(
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectFirst_OnOneItem_SelectsIt()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                [
                    MakeInfo(
                        "only"),
                ]);

        tuiState
            .SelectFirst();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Equal(
                "only",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectLast_AfterListGrows_ReachesTheNewLastRoot()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    2));

        tuiState
            .SelectLast();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    4));

        // Growing the list must not move the selection by itself...
        Assert
            .Equal(
                1,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        tuiState
            .SelectLast();

        // ...but SelectLast reads the current length.
        Assert
            .Equal(
                3,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Equal(
                "/ws/3",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectLast_OnEmptyList_StaysAtZeroWithNoRoot()
    {
        TuiState tuiState
            = new();

        tuiState
            .SelectLast();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Null(
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectLast_OnManyItems_SelectsTheLastRoot()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    7));

        tuiState
            .SelectLast();

        Assert
            .Equal(
                6,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Equal(
                "/ws/6",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectLast_OnOneItem_SelectsIt()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                [
                    MakeInfo(
                        "only"),
                ]);

        tuiState
            .SelectLast();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Equal(
                "only",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectLast_ThenListEmpties_SelectionResetsAndRootIsNull()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    3));

        tuiState
            .SelectLast();

        tuiState
            .UpdateFromList(
                []);

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Null(
                tuiState
                    .TryGetSelectedWorkspaceRoot());

        // SelectLast on the now-empty list must not go negative.
        tuiState
            .SelectLast();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);
    }

    [Fact]
    public void SelectLast_ThenListShrinks_SelectionClampsToNewLastRoot()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    5));

        tuiState
            .SelectLast();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    2));

        Assert
            .Equal(
                1,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        // The selection must index into the new list, not the old one.
        Assert
            .Equal(
                "/ws/1",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SelectUpAndDown_OnEmptyList_StayAtZero()
    {
        TuiState tuiState
            = new();

        tuiState
            .SelectDown();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        tuiState
            .SelectUp();

        Assert
            .Equal(
                0,
                tuiState
                    .Snapshot()
                    .SelectionIndex);

        Assert
            .Null(
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void SetDisconnected_IsReflectedInSnapshotBothWays()
    {
        TuiState tuiState
            = new();

        Assert
            .False(
                tuiState
                    .Snapshot()
                    .Disconnected);

        tuiState
            .SetDisconnected(
                true);

        Assert
            .True(
                tuiState
                    .Snapshot()
                    .Disconnected);

        tuiState
            .SetDisconnected(
                false);

        Assert
            .False(
                tuiState
                    .Snapshot()
                    .Disconnected);
    }

    [Fact]
    public void SetDisconnected_LeavesSelectionAndSessionsAlone()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    3));

        tuiState
            .SelectLast();

        tuiState
            .SetDisconnected(
                true);

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .Equal(
                2,
                tuiSnapshot
                    .SelectionIndex);

        Assert
            .Equal(
                3,
                tuiSnapshot
                    .Sessions
                    .Count);

        Assert
            .Equal(
                "/ws/2",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void Snapshot_IsAPointInTimeCopy()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    3));

        var before
            = tuiState
                .Snapshot();

        tuiState
            .SelectLast();

        tuiState
            .ToggleHelp();

        tuiState
            .SetDisconnected(
                true);

        tuiState
            .OpenAddModal();

        tuiState
            .SetAddModalInput(
                "typed");

        tuiState
            .UpdateFromList(
                []);

        Assert
            .Equal(
                0,
                before
                    .SelectionIndex);

        Assert
            .False(
                before
                    .HelpVisible);

        Assert
            .False(
                before
                    .Disconnected);

        Assert
            .False(
                before
                    .AddModalVisible);

        Assert
            .Equal(
                "",
                before
                    .AddModalInput);

        Assert
            .Equal(
                3,
                before
                    .Sessions
                    .Count);
    }

    [Fact]
    public void Snapshot_OfFreshState_HasEverythingOff()
    {
        var tuiSnapshot
            = new TuiState()
                .Snapshot();

        Assert
            .False(
                tuiSnapshot
                    .AddModalVisible);

        Assert
            .Equal(
                "",
                tuiSnapshot
                    .AddModalInput);

        Assert
            .False(
                tuiSnapshot
                    .Disconnected);

        Assert
            .False(
                tuiSnapshot
                    .HelpVisible);

        Assert
            .Equal(
                0,
                tuiSnapshot
                    .SelectionIndex);

        Assert
            .Empty(
                tuiSnapshot
                    .Sessions);
    }

    [Fact]
    public void ToggleHelp_LeavesDisconnectedAndSelectionAlone()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    2));

        tuiState
            .SelectLast();

        tuiState
            .SetDisconnected(
                true);

        tuiState
            .ToggleHelp();

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .True(
                tuiSnapshot
                    .HelpVisible);

        Assert
            .True(
                tuiSnapshot
                    .Disconnected);

        Assert
            .Equal(
                1,
                tuiSnapshot
                    .SelectionIndex);
    }

    [Fact]
    public void ToggleHelp_OnceShowsTwiceHides()
    {
        TuiState tuiState
            = new();

        tuiState
            .ToggleHelp();

        Assert
            .True(
                tuiState
                    .Snapshot()
                    .HelpVisible);

        tuiState
            .ToggleHelp();

        Assert
            .False(
                tuiState
                    .Snapshot()
                    .HelpVisible);

        tuiState
            .ToggleHelp();

        Assert
            .True(
                tuiState
                    .Snapshot()
                    .HelpVisible);
    }

    [Fact]
    public void TryGetSelectedWorkspaceRoot_FollowsTheSelection()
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

        Assert
            .Equal(
                "a",
                tuiState
                    .TryGetSelectedWorkspaceRoot());

        tuiState
            .SelectDown();

        Assert
            .Equal(
                "b",
                tuiState
                    .TryGetSelectedWorkspaceRoot());

        tuiState
            .SelectLast();

        Assert
            .Equal(
                "c",
                tuiState
                    .TryGetSelectedWorkspaceRoot());

        tuiState
            .SelectUp();

        Assert
            .Equal(
                "b",
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void TryGetSelectedWorkspaceRoot_IsNullWhenEmpty()
    {
        TuiState tuiState
            = new();

        Assert
            .Null(
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    [Fact]
    public void UpdateFromList_Null_ClearsSessionsAndSelection()
    {
        TuiState tuiState
            = new();

        tuiState
            .UpdateFromList(
                ManyInfos(
                    3));

        tuiState
            .SelectLast();

        tuiState
            .UpdateFromList(
                null);

        var tuiSnapshot
            = tuiState
                .Snapshot();

        Assert
            .Empty(
                tuiSnapshot
                    .Sessions);

        Assert
            .Equal(
                0,
                tuiSnapshot
                    .SelectionIndex);

        Assert
            .Null(
                tuiState
                    .TryGetSelectedWorkspaceRoot());
    }

    private static WorkspaceSessionInfo[] ManyInfos(
        int count)
        => Enumerable
            .Range(
                0,
                count)
            .Select(
                i => MakeInfo(
                    $"/ws/{i}"))
            .ToArray();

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
