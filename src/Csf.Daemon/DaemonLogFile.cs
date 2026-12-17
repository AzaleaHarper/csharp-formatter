using System.Globalization;
using System.Text;

namespace Csf.Daemon;

/// <summary>
/// The daemon's log file beside its endpoint, <c>csf-daemon.log</c> in the socket's folder
/// (<see cref="PathFor"/>). A daemon started for a run has no terminal: its spawner closes
/// the streams it started it with, so nothing it said on them was ever read. Given
/// <c>--log</c> with this path, it writes what it says outside a run there instead: its
/// start lines, an evicted workspace, a run that failed. One line each, with the UTC time it
/// was written; truncated when the daemon starts, so the file is the running daemon's. A
/// run's own output is not in it: that streams to the run's client.
/// </summary>
public static class DaemonLogFile
{
    public const string FileName
        = "csf-daemon.log";

    /// <summary>
    /// Opens <paramref name="path"/> for writing, truncating it, and returns a writer that
    /// stamps each line with the UTC time, flushes each write, and may be written from any
    /// thread. Its folder is created when missing.
    /// </summary>
    public static TextWriter Open(
        string path)
    {
        if (Path
                .GetDirectoryName(
                    path) is
            {
                Length: > 0
            } folder)
        {
            Directory
                .CreateDirectory(
                    folder);
        }

        FileStream fileStream
            = new(
                path,
                FileMode.Create,
                FileAccess.Write,
                FileShare.ReadWrite);

        StreamWriter streamWriter
            = new(
                fileStream)
            {
                AutoFlush = true,
                NewLine = "\n",
            };

        return TextWriter
            .Synchronized(
                new TimestampedWriter(
                    streamWriter));
    }

    /// <summary>
    /// The log file's path for <paramref name="endpoint"/>: beside a socket path, or in
    /// the temp folder for a pipe name, as <see cref="DaemonPidFile.PathFor"/> does.
    /// </summary>
    public static string PathFor(
        string endpoint)
        => Path
            .IsPathRooted(
                endpoint)
            ? Path
                .Combine(
                    Path
                        .GetDirectoryName(
                            endpoint)
                        ?? Path.GetTempPath(),
                    FileName)
            : Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-{endpoint}.log");

    /// <summary>
    /// Writes each line it is given after the UTC time it began, <c>2026-01-31T12:00:00.000Z</c>,
    /// whichever writes the line arrives in.
    /// </summary>
    private sealed class TimestampedWriter(
        TextWriter inner)
        : TextWriter
    {
        private bool _atLineStart
            = true;

        public override Encoding Encoding
            => inner
                .Encoding;

        protected override void Dispose(
            bool disposing)
        {
            if (disposing)
            {
                inner
                    .Dispose();
            }

            base
                .Dispose(
                    disposing);
        }

        public override void Flush()
            => inner
                .Flush();

        public override void Write(
            char value)
        {
            StampLineStart();

            inner
                .Write(
                    value);

            _atLineStart
                = value == '\n';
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
            while (!buffer
                .IsEmpty)
            {
                StampLineStart();

                var newline
                    = buffer
                        .IndexOf(
                            '\n');

                var line
                    = newline < 0
                        ? buffer
                        : buffer[..(newline + 1)];

                inner
                    .Write(
                        line);

                _atLineStart
                    = newline >= 0;

                buffer
                    = buffer[line.Length..];
            }
        }

        private void StampLineStart()
        {
            if (!_atLineStart)
            {
                return;
            }

            inner
                .Write(
                    DateTime
                        .UtcNow
                        .ToString(
                            "yyyy-MM-dd'T'HH:mm:ss.fff'Z' ",
                            CultureInfo.InvariantCulture));

            _atLineStart
                = false;
        }

        public override void Write(
            string? value)
            => Write(
                value
                    .AsSpan());
    }
}
