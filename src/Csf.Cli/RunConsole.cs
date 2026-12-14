using System.Text;

namespace Csf.Cli;

/// <summary>
/// Sends what a run writes to the console to the client the daemon runs it for. The daemon
/// puts these writers in place of <see cref="Console.Out"/> and <see cref="Console.Error"/>
/// when it starts; each write then goes to the streams of the run whose async flow makes
/// it, or to the daemon's own console outside a run. The pipeline writes to the console as
/// it does in its own process, so none of its writes can miss the client.
/// </summary>
internal sealed class RunConsole(
    TextWriter daemonConsole,
    bool isError)
    : TextWriter
{
    private static readonly AsyncLocal<RunStreams?> Streams
        = new();

    public override Encoding Encoding
        => Target
            .Encoding;

    private TextWriter Target
        => Streams
            .Value is { } streams
            ? isError
                ? streams
                    .Error
                : streams
                    .Output
            : daemonConsole;

    public override void Flush()
        => Target
            .Flush();

    /// <summary>
    /// Puts the routing writers in place of the process's console streams.
    /// </summary>
    public static void Install()
    {
        Console
            .SetError(
                new RunConsole(
                    Console.Error,
                    isError: true));

        Console
            .SetOut(
                new RunConsole(
                    Console.Out,
                    isError: false));
    }

    /// <summary>
    /// Sends the console writes of the calling async flow, and of the work it starts, to
    /// <paramref name="error"/> and <paramref name="output"/> until the result is disposed.
    /// </summary>
    public static IDisposable Use(
        TextWriter error,
        TextWriter output)
    {
        var previous
            = Streams
                .Value;

        Streams
            .Value
            = new RunStreams(
                error,
                output);

        return new Restore(
            previous);
    }

    public override void Write(
        char value)
        => Target
            .Write(
                value);

    public override void Write(
        char[] buffer,
        int index,
        int count)
        => Target
            .Write(
                buffer,
                index,
                count);

    public override void Write(
        ReadOnlySpan<char> buffer)
        => Target
            .Write(
                buffer);

    public override void Write(
        string? value)
        => Target
            .Write(
                value);

    public override void WriteLine()
        => Target
            .WriteLine();

    public override void WriteLine(
        ReadOnlySpan<char> buffer)
        => Target
            .WriteLine(
                buffer);

    public override void WriteLine(
        string? value)
        => Target
            .WriteLine(
                value);

    private sealed class Restore(
        RunStreams? previous)
        : IDisposable
    {
        public void Dispose()
            => Streams.Value = previous;
    }

    private sealed record RunStreams(
        TextWriter Error,
        TextWriter Output);
}
