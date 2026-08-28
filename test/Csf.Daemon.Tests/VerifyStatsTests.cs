using Xunit;

namespace Csf.Daemon.Tests;

public class VerifyStatsTests
{
    [Fact]
    public void Concurrent_Increments_Are_Atomic()
    {
        VerifyStats verifyStats
            = new();

        Parallel
            .For(
                0,
                1000,
                _ => verifyStats.RecordSample());

        Assert
            .Equal(
                1000,
                verifyStats.Sampled);
    }

    [Fact]
    public void RecordMismatch_Increments_Mismatches_Only()
    {
        VerifyStats verifyStats
            = new();

        verifyStats
            .RecordMismatch();

        Assert
            .Equal(
                0,
                verifyStats.Sampled);

        Assert
            .Equal(
                1,
                verifyStats.Mismatches);
    }

    [Fact]
    public void RecordSample_Increments_Sampled_Only()
    {
        VerifyStats verifyStats
            = new();

        verifyStats
            .RecordSample();

        verifyStats
            .RecordSample();

        Assert
            .Equal(
                2,
                verifyStats.Sampled);

        Assert
            .Equal(
                0,
                verifyStats.Mismatches);
    }

    [Fact]
    public void Sampled_And_Mismatches_Start_At_Zero()
    {
        VerifyStats verifyStats
            = new();

        Assert
            .Equal(
                0,
                verifyStats.Sampled);

        Assert
            .Equal(
                0,
                verifyStats.Mismatches);
    }
}
