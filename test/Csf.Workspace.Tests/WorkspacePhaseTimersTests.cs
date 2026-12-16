using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Tests the OFF-by-default contract of <see cref="WorkspacePhaseTimers"/>, the state a normal
/// run (and the test process, which does not set <c>CSF_PHASE_TIMINGS</c>) is in. When off the
/// timer must be a true no-op: <see cref="WorkspacePhaseTimers.Now"/> returns 0,
/// <see cref="WorkspacePhaseTimers.Add"/> does nothing, and
/// <see cref="WorkspacePhaseTimers.Report"/> emits no output. The ON path is exercised end to
/// end by running csf with <c>CSF_PHASE_TIMINGS=1</c>; it cannot be toggled within a single
/// test process because <see cref="WorkspacePhaseTimers.Enabled"/> is read once at type load.
/// </summary>
public sealed class WorkspacePhaseTimersTests
{
    [Fact]
    public void When_Off_Now_Returns_Zero()
    {
        Assert
            .False(
                WorkspacePhaseTimers.Enabled);

        Assert
            .Equal(
                0L,
                WorkspacePhaseTimers.Now());
    }

    [Fact]
    public void When_Off_Report_Writes_Nothing()
    {
        StringWriter stringWriter
            = new();

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.ReorderCollect,
                WorkspacePhaseTimers.Now());

        WorkspacePhaseTimers
            .Add(
                WorkspacePhase.MsBuildEval,
                startTimestamp: -1L);

        WorkspacePhaseTimers
            .Report(
                stringWriter);

        Assert
            .Equal(
                "",
                stringWriter.ToString());
    }

    [Fact]
    public void WorkspacePhase_Has_No_Member_Beyond_The_Shipped_Ones()
        => Assert
            .Equal(
                9,
                Enum
                    .GetValues<WorkspacePhase>()
                    .Length);

    // The enum's values are its report order and are shipped: a member that moves would read
    // another phase's ticks.
    [Theory]
    [InlineData(
        WorkspacePhase.MsBuildEval,
        0)]
    [InlineData(
        WorkspacePhase.AssetsParse,
        1)]
    [InlineData(
        WorkspacePhase.TreeParse,
        2)]
    [InlineData(
        WorkspacePhase.ReferenceResolve,
        3)]
    [InlineData(
        WorkspacePhase.CompilationCreate,
        4)]
    [InlineData(
        WorkspacePhase.ReorderCollect,
        5)]
    [InlineData(
        WorkspacePhase.ReorderGate,
        6)]
    [InlineData(
        WorkspacePhase.ReorderExtract,
        7)]
    [InlineData(
        WorkspacePhase.PostReorderFold,
        8)]
    public void WorkspacePhase_Members_Keep_Their_Shipped_Values(
        WorkspacePhase phase,
        int value)
        => Assert
            .Equal(
                value,
                (int)phase);
}
