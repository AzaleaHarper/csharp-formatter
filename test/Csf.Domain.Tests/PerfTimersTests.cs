using Xunit;

namespace Csf.Domain.Tests;

/// <summary>
/// Tests the OFF-by-default contract of <see cref="PerfTimers"/> — the state a normal run (and the
/// test process, which does not set <c>CSF_FINE_TIMINGS</c>) is in. When off, the timer must be a
/// true no-op so the hot path pays nothing: <see cref="PerfTimers.Now"/> returns 0,
/// <see cref="PerfTimers.Add"/>/<see cref="PerfTimers.AddRule"/> do nothing, and
/// <see cref="PerfTimers.Report"/> emits no output. The ON path is reached by setting
/// <c>CSF_FINE_TIMINGS=1</c> and beginning a run (<see cref="PerfTimers.BeginRun"/>), which reads
/// the switch again and starts the ticks over: a daemon serves many runs from one process, and
/// each run's report is that run's.
/// </summary>
public sealed class PerfTimersTests
{
    [Fact]
    public void A_New_Run_Reports_Its_Own_Time_Not_The_Last_Runs()
    {
        var fineTimings
            = Environment
                .GetEnvironmentVariable(
                    "CSF_FINE_TIMINGS");

        try
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_FINE_TIMINGS",
                    "1");

            PerfTimers.BeginRun();

            PerfTimers
                .Add(
                    PerfPhase.Parse,
                    OneSecondAgo());

            PerfTimers
                .AddRule(
                    "some_rule",
                    OneSecondAgo());

            var firstRun
                = Reported();

            Assert
                .Contains(
                    "parse=1.0",
                    firstRun,
                    StringComparison.Ordinal);

            Assert
                .Contains(
                    "some_rule",
                    firstRun,
                    StringComparison.Ordinal);

            PerfTimers.BeginRun();

            var secondRun
                = Reported();

            Assert
                .Contains(
                    "parse=0.0",
                    secondRun,
                    StringComparison.Ordinal);

            Assert
                .DoesNotContain(
                    "some_rule",
                    secondRun,
                    StringComparison.Ordinal);
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_FINE_TIMINGS",
                    fineTimings);

            PerfTimers.BeginRun();
        }
    }

    private static long OneSecondAgo()
        => System
            .Diagnostics
            .Stopwatch
            .GetTimestamp()
            - System
                .Diagnostics
                .Stopwatch
                .Frequency;

    private static string Reported()
    {
        StringWriter stringWriter
            = new();

        PerfTimers
            .Report(
                stringWriter);

        return stringWriter
            .ToString();
    }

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
                stringWriter
                    .ToString());
    }
}
