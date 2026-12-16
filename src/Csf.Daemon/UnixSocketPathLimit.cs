using System.Text;

namespace Csf.Daemon;

/// <summary>
/// A Unix socket address holds 108 bytes of path, the terminating NUL included. A longer
/// path fails at bind and connect with an error that names neither the path nor the
/// limit, and the auto-spawn then waited its whole timeout for a daemon that could never
/// listen. The check runs where the path is made, so the message comes first and says
/// what to change.
/// </summary>
public static class UnixSocketPathLimit
{
    /// <summary>The longest socket path a Unix socket address takes, in UTF-8 bytes.</summary>
    public const int MaxBytes
        = 107;

    /// <summary>
    /// Returns <paramref name="socketPath"/> when it fits a Unix socket address; throws
    /// <see cref="InvalidOperationException"/> naming the length, the limit and the way out
    /// when it does not. Windows named pipes have no such limit and pass through.
    /// </summary>
    public static string Check(
        string socketPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return socketPath;
        }

        var byteCount
            = Encoding
                .UTF8
                .GetByteCount(
                    socketPath);

        if (byteCount <= MaxBytes)
        {
            return socketPath;
        }

        throw new InvalidOperationException(
            $"The daemon socket path is {byteCount} bytes, more than a Unix socket address holds ({MaxBytes}): "
                + $"'{socketPath}'. Set XDG_RUNTIME_DIR to a shorter folder.");
    }
}
