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
    private readonly string _logFilePath;

    /// <summary>
    /// Resolves the default log path:
    /// <c>${XDG_STATE_HOME:-${HOME}/.local/state}/csf/verify-mismatches.log</c>.
    /// </summary>
    public static string DefaultPath()
    {
        var stateHome
            = Environment.GetEnvironmentVariable(
                "XDG_STATE_HOME");

        if (string.IsNullOrEmpty(stateHome))
        {
            stateHome
                = Path.Combine(
                    Environment.GetFolderPath(
                        Environment
                            .SpecialFolder
                            .UserProfile),
                    ".local",
                    "state");
        }

        return Path.Combine(
            stateHome,
            "csf",
            "verify-mismatches.log");
    }

    /// <summary>
    /// Initializes a writer that appends to <paramref name="logFilePath"/>.
    /// </summary>
    public VerifyLog(
        string logFilePath)
        => _logFilePath
            = logFilePath;

    /// <summary>
    /// Appends one JSON object as a single line. Creates the parent directory
    /// if missing. Any IO failure is swallowed (best-effort durability).
    /// </summary>
    public async Task WriteAsync(
        VerifyMismatchEntry verifyMismatchEntry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(
            verifyMismatchEntry);

        try
        {
            var parentDirectory
                = Path.GetDirectoryName(
                    _logFilePath);

            if (!string.IsNullOrEmpty(parentDirectory))
            {
                Directory.CreateDirectory(
                    parentDirectory);
            }

            var serialized
                = JsonSerializer.Serialize(
                    verifyMismatchEntry,
                    VerifyMismatchJsonContext
                        .Default
                        .VerifyMismatchEntry);

            await File
                .AppendAllTextAsync(
                    _logFilePath,
                    serialized + "\n",
                    Encoding
                        .UTF8,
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
