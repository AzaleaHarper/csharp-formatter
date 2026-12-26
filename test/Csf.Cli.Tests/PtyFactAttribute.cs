using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A fact that drives the TUI in a pseudo-terminal through <c>script(1)</c>, which Linux
/// has. There it runs; elsewhere it is skipped and says so, instead of returning at once
/// and counting as passed.
/// </summary>
internal sealed class PtyFactAttribute
    : FactAttribute
{
    public PtyFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip
                = "drives the TUI in a pseudo-terminal through script(1), which is Linux's";
        }
    }
}
