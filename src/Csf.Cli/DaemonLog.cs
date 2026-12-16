using Csf.Daemon;

namespace Csf.Cli;

/// <summary>
/// Where the daemon's own lines go. Without <c>--log</c> they go to its stderr, as any
/// command's do: a daemon started by hand in a terminal is read there. With <c>--log
/// &lt;path&gt;</c> they go to that file (<see cref="DaemonLogFile.Open"/>), which the
/// auto-started daemon is given, with the file beside its socket, because its spawner closes
/// the streams it started it with. The console streams are swapped before
/// <see cref="RunConsole.Install"/>, so a run's writes still reach its client and only what
/// the daemon says outside a run reaches the file.
/// </summary>
internal sealed class DaemonLog
    : IDisposable
{
    private readonly TextWriter? _file;

    private readonly TextWriter _originalError;

    private readonly TextWriter _originalOutput;

    private DaemonLog(
        TextWriter? file,
        TextWriter originalError,
        TextWriter originalOutput)
    {
        _file
            = file;

        _originalError
            = originalError;

        _originalOutput
            = originalOutput;
    }

    /// <summary>
    /// Sends the console to the file at <paramref name="path"/> until the result is
    /// disposed; with a null <paramref name="path"/> the console is left as it is.
    /// </summary>
    public static DaemonLog Begin(
        string? path)
    {
        var originalError
            = Console.Error;

        var originalOutput
            = Console.Out;

        if (path is null)
        {
            return new DaemonLog(
                file: null,
                originalError,
                originalOutput);
        }

        var file
            = DaemonLogFile
                .Open(
                    path);

        Console
            .SetError(
                file);

        Console
            .SetOut(
                file);

        return new DaemonLog(
            file,
            originalError,
            originalOutput);
    }

    public void Dispose()
    {
        if (_file is null)
        {
            return;
        }

        Console
            .SetError(
                _originalError);

        Console
            .SetOut(
                _originalOutput);

        _file
            .Dispose();
    }
}
