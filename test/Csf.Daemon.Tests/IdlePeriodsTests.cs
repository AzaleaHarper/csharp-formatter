using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// <see cref="IdlePeriods.TenthClamped"/> replaced two spellings of the same rule: the
/// session pool divided the <see cref="TimeSpan"/> and compared, the server clamped
/// milliseconds. Each row is one caller's bounds with a whole below, between and above
/// them; the helper must give what both spellings gave, to the tick.
/// </summary>
public sealed class IdlePeriodsTests
{
    [Theory]
    [InlineData(
        100,
        1_000,
        60_000)]
    [InlineData(
        300_000,
        1_000,
        60_000)]
    [InlineData(
        3_600_000,
        1_000,
        60_000)]
    [InlineData(
        300,
        100,
        30_000)]
    [InlineData(
        60_000,
        100,
        30_000)]
    [InlineData(
        3_600_000,
        100,
        30_000)]
    public void Tenth_Clamped_Agrees_With_Both_Spellings_It_Replaced(
        int wholeMilliseconds,
        int minMilliseconds,
        int maxMilliseconds)
    {
        var whole
            = TimeSpan
                .FromMilliseconds(
                    wholeMilliseconds);

        var min
            = TimeSpan
                .FromMilliseconds(
                    minMilliseconds);

        var max
            = TimeSpan
                .FromMilliseconds(
                    maxMilliseconds);

        var actual
            = IdlePeriods
                .TenthClamped(
                    max,
                    min,
                    whole);

        Assert
            .Equal(
                DividedThenCompared(
                    max,
                    min,
                    whole),
                actual);

        Assert
            .Equal(
                ClampedMilliseconds(
                    max,
                    min,
                    whole),
                actual);
    }

    // The pool's former spelling.
    private static TimeSpan DividedThenCompared(
        TimeSpan max,
        TimeSpan min,
        TimeSpan whole)
    {
        var tenth
            = whole / 10;

        if (tenth < min)
        {
            return min;
        }

        return tenth > max
            ? max
            : tenth;
    }

    // The server's former spelling.
    private static TimeSpan ClampedMilliseconds(
        TimeSpan max,
        TimeSpan min,
        TimeSpan whole)
        => TimeSpan
            .FromMilliseconds(
                Math
                    .Clamp(
                        whole.TotalMilliseconds / 10,
                        min
                            .TotalMilliseconds,
                        max
                            .TotalMilliseconds));
}
