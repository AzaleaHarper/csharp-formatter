using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// The off-by-default contract of <see cref="WorkspacePhaseTimers"/>, the state of a normal run and
/// of the test process (which does not set <c>CSF_PHASE_TIMINGS</c>):
/// <see cref="WorkspacePhaseTimers.Now"/> returns 0, <see cref="WorkspacePhaseTimers.Add"/> does nothing
/// and <see cref="WorkspacePhaseTimers.Report"/> writes nothing.
/// <c>Loading.RunScopeEnvironmentTests</c> covers the on path.
/// </summary>
[Collection("RunScope")]
public sealed class WorkspacePhaseTimersTests
{
    [Fact]
    public void When_Off_Now_Returns_Zero()
    {
        Assert.False(
            WorkspacePhaseTimers.Enabled);

        Assert.Equal(
            0L,
            WorkspacePhaseTimers.Now());
    }

    [Fact]
    public void When_Off_Report_Writes_Nothing()
    {
        StringWriter stringWriter
            = new();

        WorkspacePhaseTimers.Add(
            WorkspacePhase.ReorderCollect,
            WorkspacePhaseTimers.Now());

        WorkspacePhaseTimers.Add(
            WorkspacePhase.MsBuildEval,
            startTimestamp: -1L);

        WorkspacePhaseTimers.Report(
            stringWriter);

        Assert.Equal(
            "",
            stringWriter.ToString());
    }

    [Fact]
    public void WorkspacePhase_Has_No_Member_Beyond_The_Shipped_Ones()
        => Assert.Equal(
            9,
            Enum.GetValues<WorkspacePhase>()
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
        => Assert.Equal(
            value,
            (int)phase);
}
