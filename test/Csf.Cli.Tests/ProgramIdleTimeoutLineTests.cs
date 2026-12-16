using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon's start line about its lifetime says the truth for both cases: no idle timeout
/// (the auto-started daemon's, which runs until stopped) and a configured one.
/// </summary>
public class ProgramIdleTimeoutLineTests
{
    [Fact]
    public void A_Configured_Timeout_Is_Said_In_Seconds()
        => Assert
            .Equal(
                "csf daemon: idle-timeout=7200s; stops after that long without a run",
                Program
                    .DescribeIdleTimeout(
                        TimeSpan
                            .FromHours(
                                2)));

    [Fact]
    public void No_Timeout_Says_The_Daemon_Runs_Until_Stopped()
        => Assert
            .Equal(
                "csf daemon: idle-timeout=none; runs until stopped",
                Program
                    .DescribeIdleTimeout(
                        null));
}
