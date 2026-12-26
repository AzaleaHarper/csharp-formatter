using System.Runtime.InteropServices;

namespace Csf.Cli;

/// <summary>
/// Keeps this process's standard handles from a process it starts on Windows. There a started
/// process inherits every inheritable handle of its starter, not only the streams it is given,
/// and the pipes a caller redirects csf to are inheritable. The daemon would hold them for as
/// long as it lives, and a caller that reads csf's output to its end, as an editor does, would
/// wait that long. On Unix a started process gets only the streams it is given.
/// </summary>
internal static class WindowsStandardHandles
{
    private const uint HandleFlagInherit
        = 1;

    // STD_INPUT_HANDLE, STD_OUTPUT_HANDLE and STD_ERROR_HANDLE.
    private static readonly int[] StandardHandles
        =
        [
            -10,
            -11,
            -12,
        ];

    /// <summary>
    /// Runs <paramref name="start"/> while no standard handle is inheritable, then makes those
    /// that were inheritable so again, for the processes csf starts with its own streams.
    /// </summary>
    public static T KeptFrom<T>(
        Func<T> start)
    {
        if (!OperatingSystem.IsWindows())
        {
            return start();
        }

        List<nint> kept
            = new();

        foreach (var standardHandle in StandardHandles)
        {
            // A handle that is missing or closed answers false, and there is nothing to keep.
            var handle
                = GetStdHandle(standardHandle);

            if (GetHandleInformation(
                handle,
                out var flags)
                && (flags & HandleFlagInherit)
                    != 0
                && SetHandleInformation(
                    handle,
                    HandleFlagInherit,
                    0))
            {
                kept.Add(handle);
            }
        }

        try
        {
            return start();
        }
        finally
        {
            foreach (var handle in kept)
            {
                SetHandleInformation(
                    handle,
                    HandleFlagInherit,
                    HandleFlagInherit);
            }
        }
    }

    [DllImport("kernel32")]
    private extern static nint GetStdHandle(
        int standardHandle);

    [DllImport("kernel32")]
    private extern static bool GetHandleInformation(
        nint handle,
        out uint flags);

    [DllImport("kernel32")]
    private extern static bool SetHandleInformation(
        nint handle,
        uint mask,
        uint flags);
}
