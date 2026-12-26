using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A fact about the daemon's Unix socket file: what a killed daemon leaves behind, how long
/// its path may be. On Windows the daemon has a named pipe, which is no file and ends with
/// its process, so there the fact is skipped and says so.
/// </summary>
internal sealed class UnixSocketFactAttribute
    : FactAttribute
{
    public UnixSocketFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip
                = "about the daemon's Unix socket file; on Windows the daemon has a named pipe, which is no file";
        }
    }
}
