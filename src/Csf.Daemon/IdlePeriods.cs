namespace Csf.Daemon;

/// <summary>
/// The rule both of the daemon's idle timers follow: look a tenth as often as the time a
/// thing may sit idle, within bounds. The thing is then noticed soon after it idles out,
/// a short idle time does not spin, and a long one does not sleep past a shutdown.
/// </summary>
internal static class IdlePeriods
{
    /// <summary>How many looks fit in one idle time.</summary>
    public const double Fraction
        = 10;

    /// <summary>
    /// A <see cref="Fraction"/>th of <paramref name="whole"/>, raised to <paramref name="min"/>
    /// or lowered to <paramref name="max"/> when it falls outside them.
    /// </summary>
    public static TimeSpan TenthClamped(
        TimeSpan max,
        TimeSpan min,
        TimeSpan whole)
    {
        var tenth
            = whole / Fraction;

        if (tenth < min)
        {
            return min;
        }

        return tenth > max
            ? max
            : tenth;
    }
}
