namespace Csf.Daemon;

/// <summary>
/// The daemon's Unix domain socket path, <c>${XDG_RUNTIME_DIR:-/tmp}/csf/global.sock</c>:
/// one per user session, since one daemon serves every workspace.
/// </summary>
public static class GlobalSocketPath
{
    /// <summary>The socket path; its folder is created when missing.</summary>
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
