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

    /// <summary>
    /// The daemon's own error stream, for what the daemon says about itself: a run's writes
    /// to <see cref="Console.Error"/> go to its client. The process's stream until
    /// <see cref="Install"/>.
    /// </summary>
    public static TextWriter DaemonError { get; private set; }
        = Console.Error;

    /// <summary>The daemon's own output stream; see <see cref="DaemonError"/>.</summary>
    public static TextWriter DaemonOutput { get; private set; }
        = Console.Out;

    public override Encoding Encoding
        => Target
            .Encoding;

    private TextWriter Target
        => Streams
            .Value is { } streams
            ? StreamOf(
                streams)
            : daemonConsole;

    public override void Flush()
        => Target
            .Flush();

    /// <summary>
    /// Puts the routing writers in place of the process's console streams.
    /// </summary>
    public static void Install()
    {
        DaemonError
            = Console.Error;

        DaemonOutput
            = Console.Out;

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
    /// Records what the calling async flow writes to the error stream until the result is
    /// disposed; the writes go on to where they went. What a workspace load says is kept
    /// this way, to be said again by the runs that reuse the loaded workspace.
    /// </summary>
    public static Recording RecordError()
    {
        var previous
            = Streams
                .Value;

        Recording recording
            = new(
                previous,
                previous
                    ?.Error
                    ?? DaemonError);

        Streams
            .Value
            = new RunStreams(
                recording
                    .Tee,
                previous
                    ?.Output
                    ?? DaemonOutput);

        return recording;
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

    private TextWriter StreamOf(
        RunStreams streams)
        => isError
            ? streams
                .Error
            : streams
                .Output;

    /// <summary>What a flow wrote to the error stream while this was in place.</summary>
    public sealed class Recording
        : IDisposable
    {
        private readonly RunStreams? _previous;

        private readonly StringBuilder _text
            = new();

        internal Recording(
            RunStreams? previous,
            TextWriter target)
        {
            _previous
                = previous;

            Tee
                = new TeeWriter(
                    _text,
                    target);
        }

        internal TextWriter Tee { get; }

        /// <summary>The text written so far.</summary>
        public string Text
        {
            get
            {
                lock (_text)
                {
                    return _text
                        .ToString();
                }
            }
        }

        public void Dispose()
            => Streams
                .Value = _previous;
    }

    private sealed class Restore(
        RunStreams? previous)
        : IDisposable
    {
        public void Dispose()
            => Streams
                .Value = previous;
    }

    internal sealed record RunStreams(
        TextWriter Error,
        TextWriter Output);

    // Writes to a target and keeps a copy. The pipeline writes from parallel loops, so the
    // copy is taken under a lock; the target orders its own writes.
    private sealed class TeeWriter(
        StringBuilder record,
        TextWriter target)
        : TextWriter
    {
        public override Encoding Encoding
            => target
                .Encoding;

        public override void Flush()
            => target
                .Flush();

        public override void Write(
            char value)
        {
            lock (record)
            {
                record
                    .Append(
                        value);
            }

            target
                .Write(
                    value);
        }

        public override void Write(
            char[] buffer,
            int index,
            int count)
            => Write(
                buffer
                    .AsSpan(
                        index,
                        count));

        public override void Write(
            ReadOnlySpan<char> buffer)
        {
            lock (record)
            {
                record
                    .Append(
                        buffer);
            }

            target
                .Write(
                    buffer);
        }

        public override void Write(
            string? value)
            => Write(
                value
                    .AsSpan());

        public override void WriteLine()
            => Write(
                CoreNewLine);

        public override void WriteLine(
            ReadOnlySpan<char> buffer)
        {
            Write(
                buffer);

            WriteLine();
        }

        public override void WriteLine(
            string? value)
            => WriteLine(
                value
                    .AsSpan());
    }
}
