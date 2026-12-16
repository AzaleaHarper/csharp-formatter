namespace Csf.Daemon;

/// <summary>
/// Resolves the multi-workspace daemon's shared Unix domain socket path:
/// <c>${XDG_RUNTIME_DIR:-/tmp}/csf/global.sock</c>. Used by both the daemon server
/// (which binds it) and the client (which connects to it). One global socket per
/// user session — the daemon serves any workspace via per-request routing (#207 M1).
/// </summary>
public static class GlobalSocketPath
{
    /// <summary>
    /// Returns the global socket path and ensures the containing directory exists.
    /// </summary>
    public static string Resolve()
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

        var socketDir
            = Path
                .Combine(
                    baseDir,
                    "csf");

        Directory
            .CreateDirectory(
                socketDir);

        return UnixSocketPathLimit
            .Check(
                Path
                    .Combine(
                        socketDir,
                        "global.sock"));
    }
}
