using Xunit;

namespace Csf.Domain.Tests;

/// <summary>
/// Tests the OFF-by-default contract of <see cref="PerfTimers"/> — the state a normal run (and the
/// test process, which does not set <c>CSF_FINE_TIMINGS</c>) is in. When off, the timer must be a
/// true no-op so the hot path pays nothing: <see cref="PerfTimers.Now"/> returns 0,
/// <see cref="PerfTimers.Add"/>/<see cref="PerfTimers.AddRule"/> do nothing, and
/// <see cref="PerfTimers.Report"/> emits no output. (The ON path is exercised end-to-end by running
/// csf with <c>CSF_FINE_TIMINGS=1</c>; it cannot be toggled within a single test process because
/// <see cref="PerfTimers.Enabled"/> is read once at type load.)
/// </summary>
public sealed class PerfTimersTests
{
    [Fact]
    public void When_Off_Now_Returns_Zero()
    {
        Assert
            .False(
                PerfTimers.Enabled);

        Assert
            .Equal(
                0L,
                PerfTimers.Now());
    }

    [Fact]
    public void When_Off_Report_Writes_Nothing()
    {
        StringWriter stringWriter
            = new();

        PerfTimers
            .Add(
                PerfPhase.Rewrite,
                PerfTimers.Now());

        PerfTimers
            .AddRule(
                "some_rule",
                PerfTimers.Now());

        PerfTimers
            .Report(
                stringWriter);

        Assert
            .Equal(
                "",
                stringWriter.ToString());
    }
}
