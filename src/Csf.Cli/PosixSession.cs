using System.Runtime.InteropServices;

namespace Csf.Cli;

/// <summary>
/// Puts the daemon in a session of its own. Spawned by a client, it was in the client's
/// process group and session: the terminal's Ctrl-C (SIGINT to the foreground group) and
/// the terminal closing (SIGHUP to the session) killed it with the TUI, and the socket
/// file it left made the next start fail. A daemon started from a shell is already a group
/// leader; setsid then fails and changes nothing, which is right for a daemon run by hand.
/// </summary>
internal static class PosixSession
{
    public static void Detach()
    {
        if (!OperatingSystem.IsLinux()
            && !OperatingSystem.IsMacOS())
        {
            return;
        }

        _
            = SetSessionId();
    }

    [DllImport(
        "libc",
        EntryPoint = "setsid",
        SetLastError = true)]
    private extern static int SetSessionId();
}
