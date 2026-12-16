using System.Text;
using System.Text.Json;

namespace Csf.Cli;

/// <summary>
/// Append-only JSONL writer for verify-mode mismatches at
/// <c>${XDG_STATE_HOME:-~/.local/state}/csf/verify-mismatches.log</c>.
/// Best-effort: every IO failure is caught and swallowed so a log-file
/// hiccup never crashes the daemon. Stderr is the loud channel; this is
/// the durable channel.
/// </summary>
public sealed class VerifyLog
{
    private static readonly UTF8Encoding Utf8WithoutByteOrderMark
        = new(
            encoderShouldEmitUTF8Identifier: false);

    private readonly string _logFilePath;

    /// <summary>
    /// Initializes a writer that appends to <paramref name="logFilePath"/>.
    /// </summary>
    public VerifyLog(
        string logFilePath)
        => _logFilePath = logFilePath;

    /// <summary>
    /// Resolves the default log path. On Unix:
    /// <c>${XDG_STATE_HOME:-${HOME}/.local/state}/csf/verify-mismatches.log</c>.
    /// On Windows, where there is no XDG convention, it falls back to
    /// <c>%LOCALAPPDATA%\csf\verify-mismatches.log</c> (an explicit
    /// <c>XDG_STATE_HOME</c> still wins on any OS).
    /// </summary>
    public static string DefaultPath()
        => Path
            .Combine(
                StateHome(),
                "csf",
                "verify-mismatches.log");

    // The base state directory: an explicit XDG_STATE_HOME on any OS, else the
    // OS-default — %LOCALAPPDATA% on Windows, ~/.local/state on Unix.
    private static string StateHome()
    {
        var stateHome
            = Environment
                .GetEnvironmentVariable(
                    "XDG_STATE_HOME");

        if (!string
            .IsNullOrEmpty(
                stateHome))
        {
            return stateHome;
        }

        if (OperatingSystem.IsWindows())
        {
            return Environment
                .GetFolderPath(
                    Environment
                        .SpecialFolder
                        .LocalApplicationData);
        }

        return Path
            .Combine(
                Environment
                    .GetFolderPath(
                        Environment
                            .SpecialFolder
                            .UserProfile),
                ".local",
                "state");
    }

    /// <summary>
    /// Appends one JSON object as a single line. Creates the parent directory
    /// if missing. Any IO failure is swallowed (best-effort durability).
    /// </summary>
    public async Task WriteAsync(
        VerifyMismatchEntry verifyMismatchEntry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException
            .ThrowIfNull(
                verifyMismatchEntry);

        try
        {
            var parentDirectory
                = Path
                    .GetDirectoryName(
                        _logFilePath);

            if (!string
                .IsNullOrEmpty(
                    parentDirectory))
            {
                Directory
                    .CreateDirectory(
                        parentDirectory);
            }

            var serialized
                = JsonSerializer
                    .Serialize(
                        verifyMismatchEntry,
                        VerifyMismatchJsonContext
                            .Default
                            .VerifyMismatchEntry);

            // No byte order mark: Encoding.UTF8 writes one at the start of a new file, and
            // the first line of a log of JSON lines then begins with three bytes that no
            // JSON reader, `jq` included, accepts.
            await File
                .AppendAllTextAsync(
                    _logFilePath,
                    serialized + "\n",
                    Utf8WithoutByteOrderMark,
                    cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Best-effort: a failed write just loses one log line.
            // stderr is the loud channel.
        }
    }
}
