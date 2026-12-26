using Csf.Daemon;
using Csf.Daemon.Transport;

namespace Csf.Cli.Tests;

/// <summary>
/// The endpoint of the csf daemon whose <c>XDG_RUNTIME_DIR</c> is a test's own folder, as csf
/// itself derives it: a socket file in that folder on Unix, a pipe name on Windows, which has
/// no file. Tests ask for it here, so that they hold on both.
/// </summary>
internal static class RuntimeEndpoint
{
    /// <summary>A client of the daemon at <paramref name="endpoint"/>, over this system's transport.</summary>
    public static DaemonClient Client(
        string endpoint)
        => DaemonClient.FromExplicitPath(
            endpoint,
            transportFactory: DaemonTransport.Default);

    /// <summary>
    /// Whether a daemon has the endpoint: its socket file is there, or on Windows its pipe
    /// answers a ping.
    /// </summary>
    public static async Task<bool> ExistsAsync(
        string endpoint)
        => OperatingSystem.IsWindows()
        ? await DaemonTransport.Default
            .IsListeningAsync(
                endpoint,
                CancellationToken.None)
        : File.Exists(endpoint);

    public static string Of(
        string runtimeDirectory)
        => OperatingSystem.IsWindows()
        ? GlobalEndpoint.WindowsPipeName(
            Environment.UserName,
            runtimeDirectory)
        : Path.Combine(
            runtimeDirectory,
            "csf",
            "global.sock");
}
