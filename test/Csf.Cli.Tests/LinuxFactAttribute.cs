using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A fact that runs on Linux and is skipped elsewhere: for the tests of the bash scripts in
/// <c>scripts/</c>, and for those that wait for a daemon's socket file.
/// </summary>
internal sealed class LinuxFactAttribute
    : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip
                = "runs on Linux only";
        }
    }
}
