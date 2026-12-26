using System.Security.Cryptography;
using System.Text;

namespace Csf.Daemon.Transport;

/// <summary>
/// The daemon's endpoint, the string the server binds and the client connects to: the
/// <see cref="GlobalSocketPath"/> on Unix, a per-user pipe name on Windows. One per user
/// session, since one daemon serves every workspace.
/// </summary>
public static class GlobalEndpoint
{
    /// <summary>The endpoint for this OS, chosen by the same test as <see cref="DaemonTransport.Default"/>.</summary>
    public static string Current
        => OperatingSystem.IsWindows()
        ? WindowsPipeName(
            Environment.UserName,
            Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"))
        : GlobalSocketPath.Resolve();

    /// <summary>
    /// The pipe name for <paramref name="userName"/>, <c>csf-{hash}-global</c>: derived, so
    /// the client and the daemon agree without a discovery file; per user, so two users on
    /// one machine never share a pipe; a hash, so the name is short and free of characters
    /// a pipe name may not hold. A <paramref name="runtimeDirectory"/> (the user's
    /// <c>XDG_RUNTIME_DIR</c>) gives a pipe of its own, as it gives a socket of its own on
    /// Unix. Public for the tests.
    /// </summary>
    public static string WindowsPipeName(
        string userName,
        string? runtimeDirectory = null)
    {
        // No user name holds a NUL, so no user's name reads as another's name and folder.
        var scope
            = string.IsNullOrEmpty(runtimeDirectory)
            ? userName
            : $"{userName}\0{runtimeDirectory}";

        var hashBytes
            = SHA256.HashData(
                Encoding.UTF8
                    .GetBytes(scope));

        var userScopeHash
            = Convert.ToHexString(
                hashBytes,
                0,
                8)
                .ToLowerInvariant();

        return $"csf-{userScopeHash}-global";
    }
}
