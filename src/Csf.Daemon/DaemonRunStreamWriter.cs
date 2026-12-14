using System.Text;
using System.Threading.Channels;

namespace Csf.Daemon;

/// <summary>
/// One output stream of a run the daemon serves: each write becomes an <c>output</c>
/// response, queued for the client in the order the run made it.
/// </summary>
internal sealed class DaemonRunStreamWriter(
    ChannelWriter<DaemonResponse> responses,
    DaemonRunStart start,
    string stream)
    : TextWriter
{
    // The wire carries text, so the bytes are the client's to choose.
    public override Encoding Encoding
        => Encoding.UTF8;

    public override void Write(
        char value)
        => Send(value.ToString());

    public override void Write(
        char[] buffer,
        int index,
        int count)
        => Send(
            new string(
                buffer,
                index,
                count));

    public override void Write(
        ReadOnlySpan<char> buffer)
        => Send(
            new string(
                buffer));

    public override void Write(
        string? value)
        => Send(value);

    public override void WriteLine(
        ReadOnlySpan<char> buffer)
        => Send(
            string
                .Concat(
                    buffer,
                    NewLine));

    public override void WriteLine(
        string? value)
        => Send($"{value}{NewLine}");

    // A write made after the run ended has no client to go to, and is dropped.
    private void Send(
        string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        start
            .Signal();

        responses
            .TryWrite(
                new DaemonResponse(
                    Deferred: null,
                    EndOfLine: null,
                    Error: null,
                    Evictions: null,
                    Files: null,
                    Identity: null,
                    InsertFinalNewline: null,
                    LoadedAt: null,
                    MaxSessions: null,
                    Sessions: null,
                    Status: DaemonStatus.Output,
                    Text: text,
                    Utf8Bom: null,
                    VerifyMismatches: null,
                    VerifySampled: null,
                    Workspace: null)
                {
                    Stream = stream,
                });
    }
}
