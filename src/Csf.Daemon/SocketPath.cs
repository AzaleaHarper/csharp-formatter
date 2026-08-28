using System.Security.Cryptography;
using System.Text;

namespace Csf.Daemon;

/// <summary>
/// Resolves the per-workspace Unix domain socket path.
/// Path scheme: <c>${XDG_RUNTIME_DIR:-/tmp}/csf/&lt;sha256(absRoot)&gt;.sock</c>
/// One daemon per workspace root — distinct workspaces never share a socket.
/// </summary>
public static class SocketPath
{
    /// <summary>
    /// Returns the socket path for <paramref name="workspaceRoot"/> and ensures
    /// the containing directory exists. The path is stable for the same root
    /// (same hash → same filename) and distinct across different roots.
    /// </summary>
    public static string For(
        string workspaceRoot)
    {
        var absoluteRoot
            = Path
                .GetFullPath(
                    workspaceRoot);

        var hash
            = HashRoot(
                absoluteRoot);

        var socketDir
            = SocketDir();

        Directory
            .CreateDirectory(
                socketDir);

        return Path
            .Combine(
                socketDir,
                $"{hash}.sock");
    }

    private static string HashRoot(
        string absoluteRoot)
    {
        var bytes
            = Encoding
                .UTF8
                .GetBytes(
                    absoluteRoot);

        var hashBytes
            = SHA256
                .HashData(
                    bytes);

        return Convert
            .ToHexString(
                hashBytes)
            .ToLowerInvariant();
    }

    private static string SocketDir()
    {
        var runtimeDir
            = Environment
                .GetEnvironmentVariable(
                    "XDG_RUNTIME_DIR");

        var baseDir
            = string
                .IsNullOrEmpty(
                    runtimeDir)
                ? "/tmp"
                : runtimeDir;

        return Path
            .Combine(
                baseDir,
                "csf");
    }
}
