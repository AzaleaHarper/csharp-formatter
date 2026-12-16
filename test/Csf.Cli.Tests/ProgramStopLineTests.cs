using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon's last line names why it stopped, for each way a server loop can end.
/// </summary>
public class ProgramStopLineTests
{
    [Fact]
    public void A_Cancelled_Stop_Says_So()
        => Assert
            .Equal(
                "csf daemon: stopped; cancelled",
                Program
                    .DescribeStop(
                        DaemonStopReason.Cancelled,
                        null));

    [Fact]
    public void A_Requested_Stop_Says_So()
        => Assert
            .Equal(
                "csf daemon: stopped; shutdown requested",
                Program
                    .DescribeStop(
                        DaemonStopReason.ShutdownRequested,
                        null));

    [Fact]
    public void An_Idle_Stop_Says_How_Long_The_Daemon_Waited()
        => Assert
            .Equal(
                "csf daemon: stopped; idle for 3s without a run",
                Program
                    .DescribeStop(
                        DaemonStopReason.IdleTimeout,
                        TimeSpan
                            .FromSeconds(
                                3)));
}
