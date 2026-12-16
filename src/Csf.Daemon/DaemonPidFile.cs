namespace Csf.Daemon;

/// <summary>
/// The pid file beside an endpoint: the daemon writes its process id there when it takes
/// the endpoint and removes it when it lets go, so a client facing a daemon that accepts
/// connections but never answers can say which process to end.
/// </summary>
public static class DaemonPidFile
{
    /// <summary>Removes the pid file of <paramref name="endpoint"/>, if any.</summary>
    public static void Delete(
        string endpoint)
    {
        try
        {
            File
                .Delete(
                    PathFor(
                        endpoint));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The pid file's path for <paramref name="endpoint"/>.</summary>
    public static string PathFor(
        string endpoint)
        => Path
            .IsPathRooted(
                endpoint)
            ? $"{endpoint}.pid"
            : Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-{endpoint}.pid");

    /// <summary>The process id recorded for <paramref name="endpoint"/>, or null when there is none.</summary>
    public static int? Read(
        string endpoint)
    {
        try
        {
            return int
                .TryParse(
                    File
                        .ReadAllText(
                            PathFor(
                                endpoint))
                        .Trim(),
                    out var pid)
                ? pid
                : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Records this process as the daemon of <paramref name="endpoint"/>.</summary>
    public static void Write(
        string endpoint)
        => File
            .WriteAllText(
                PathFor(
                    endpoint),
                Environment
                    .ProcessId
                    .ToString(
                        System
                            .Globalization
                            .CultureInfo
                            .InvariantCulture));
}
