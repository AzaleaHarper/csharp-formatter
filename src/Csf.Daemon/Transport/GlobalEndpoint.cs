using System.Security.Cryptography;
using System.Text;

namespace Csf.Daemon.Transport;

/// <summary>
/// The OS-appropriate identity of the shared multi-workspace daemon endpoint — the
/// string both the server binds and the client connects to, abstracted over the
/// transport. On Unix this is the <see cref="GlobalSocketPath"/> (a filesystem path);
/// on Windows it is a deterministic per-user named-pipe name. One global endpoint per
/// user session — the daemon serves any workspace via per-request routing.
/// </summary>
public static class GlobalEndpoint
{
    /// <summary>
    /// Resolves the current OS's global daemon endpoint identity. On Unix this is the
    /// <see cref="GlobalSocketPath"/> (also ensuring the socket directory exists); on
    /// Windows it is the per-user pipe name from <see cref="WindowsPipeName"/>. Selection
    /// is by <see cref="OperatingSystem.IsWindows"/> — the same check production uses to
    /// pick the matching transport — so the endpoint and its transport always agree.
    /// </summary>
    public static string Current
        => OperatingSystem.IsWindows()
            ? WindowsPipeName(
                Environment.UserName)
            : GlobalSocketPath.Resolve();

    /// <summary>
    /// The deterministic per-user named-pipe name <c>csf-{userScopeHash}-global</c>,
    /// where <c>userScopeHash</c> is a short hex hash of <paramref name="userName"/>.
    /// Deterministic so the client and daemon agree without a discovery file;
    /// per-user so two users on one machine never share a pipe. The hash (not the raw
    /// user name) keeps the pipe name fixed-length and free of characters illegal in a
    /// pipe name. Exposed for the determinism unit test; the client connects to
    /// <c>\\.\pipe\{name}</c>.
    /// </summary>
    public static string WindowsPipeName(
        string userName)
    {
        var hashBytes
            = SHA256
                .HashData(
                    Encoding
                        .UTF8
                        .GetBytes(
                            userName));

        // 8 bytes / 16 hex chars is ample to avoid per-user collisions while keeping
        // the pipe name well under the OS length limit.
        var userScopeHash
            = Convert
                .ToHexString(
                    hashBytes,
                    0,
                    8)
                .ToLowerInvariant();

        return $"csf-{userScopeHash}-global";
    }
}
