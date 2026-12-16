using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csf.Daemon;

/// <summary>
/// Request operations the client sends to the daemon.
/// </summary>
public static class DaemonOp
{
    public const string AddWorkspace
        = "add-workspace";

    public const string Format
        = "format";

    public const string ListSessions
        = "list-sessions";

    public const string Ping
        = "ping";

    public const string Reload
        = "reload";

    public const string RemoveWorkspace
        = "remove-workspace";

    /// <summary>
    /// A whole csf run for a client: its arguments, the files it found, its working directory
    /// and its environment. The daemon runs csf's own pipeline on them, streams what the run
    /// writes, and ends with the run's exit code.
    /// </summary>
    public const string Run
        = "run";

    public const string Shutdown
        = "shutdown";
}

/// <summary>
/// Response status values the daemon returns.
/// </summary>
public static class DaemonStatus
{
    /// <summary>
    /// The answer to <c>op:"run"</c> when the daemon is already serving a run: the client
    /// runs csf in its own process instead.
    /// </summary>
    public const string Busy
        = "busy";

    public const string Changed
        = "changed";

    public const string Errored
        = "errored";

    public const string NoChange
        = "nochange";

    public const string Ok
        = "ok";

    /// <summary>
    /// Text a run wrote, in <see cref="DaemonResponse.Text"/>, to the stream named by
    /// <see cref="DaemonResponse.Stream"/>. A run sends any number of these, then <c>ok</c>
    /// with its exit code.
    /// </summary>
    public const string Output
        = "output";

    /// <summary>
    /// The first answer to <c>op:"run"</c> once the daemon has taken the run on. Before it,
    /// nothing of the run has been done, and a client that gets no further can run csf itself.
    /// </summary>
    public const string Started
        = "started";
}

/// <summary>
/// A request the client sends to the daemon over the socket (one JSON object per line).
/// <see cref="Check"/> mirrors <c>--check</c>: true means report whether the file would
/// change without writing it. <see cref="Op"/> is one of the <see cref="DaemonOp"/>
/// constants. <see cref="Path"/> is the absolute path of the file to format
/// (only meaningful for <c>op:"format"</c>). An <c>op:"run"</c> request carries the run in
/// <see cref="Arguments"/>, <see cref="Files"/>, <see cref="WorkingDirectory"/> and
/// <see cref="EnvironmentVariables"/>, and leaves the other fields at their defaults.
/// </summary>
public sealed record DaemonRequest(
    [property: JsonPropertyName("check")] bool Check,
    [property: JsonPropertyName("op")] string Op,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("workspace")] string? Workspace)
{
    /// <summary>
    /// The client's command-line arguments, as it was started with them.
    /// </summary>
    [JsonPropertyName("arguments")]
    public IReadOnlyList<string>? Arguments { get; init; }

    /// <summary>
    /// Every environment variable of the client. The run sees these and no others, as it
    /// would in the client's own process: MSBuild reads them as properties.
    /// </summary>
    [JsonPropertyName("environment")]
    public IReadOnlyDictionary<string, string>?
        EnvironmentVariables { get; init; }

    /// <summary>
    /// The files the client found to format, as it would pass them to its own run.
    /// </summary>
    [JsonPropertyName("files")]
    public IReadOnlyList<string>? Files { get; init; }

    /// <summary>
    /// The client's working directory, which the run uses as its own.
    /// </summary>
    [JsonPropertyName("workingDirectory")]
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// A control request: <paramref name="op"/> on <paramref name="workspace"/>, or on the
    /// daemon itself when that is null. No file and no check mode are involved.
    /// </summary>
    public static DaemonRequest Control(
        string op,
        string? workspace = null)
        => new(
            Check: false,
            Op: op,
            Path: null,
            Workspace: workspace);
}

/// <summary>
/// The output streams a run writes to, named in <see cref="DaemonResponse.Stream"/>.
/// </summary>
public static class DaemonStreamName
{
    public const string Error
        = "stderr";

    public const string Output
        = "stdout";
}

/// <summary>
/// A response the daemon sends back (one JSON object per line).
/// For <c>op:"format"</c>: <see cref="Status"/> is <c>changed</c>, <c>nochange</c>,
/// or <c>errored</c>; <see cref="Text"/> carries the formatted source (non-null when
/// changed/nochange and the client should write/compare it); <see cref="Error"/> is
/// non-null on <c>errored</c>.
/// For <c>op:"run"</c>: <c>started</c> once the run has begun, before anything it writes;
/// from then on its files may be written. Then any number of <c>output</c> responses, each
/// carrying text the run wrote in <see cref="Text"/> and its stream in <see cref="Stream"/>,
/// and <c>ok</c> with the run's <see cref="ExitCode"/>, or <c>errored</c> when it failed.
/// Without <c>started</c>, nothing was written: one <c>busy</c> when the daemon is serving
/// another run, or one <c>errored</c> when this one could not begin.
/// For <c>op:"ping"</c>: <see cref="Status"/> is <c>ok</c>; <see cref="Workspace"/>
/// is the resolved workspace root; <see cref="LoadedAt"/> is the ISO-8601 load time;
/// <see cref="Identity"/> is the daemon's opaque build-identity string (the client
/// compares it to its own to detect a daemon running stale formatting rules after a
/// csf rebuild — the daemon treats it as an opaque token and never interprets it);
/// <see cref="Files"/> is the number of tracked source files;
/// <see cref="Evictions"/> is the pool's lifetime LRU-eviction count and
/// <see cref="MaxSessions"/> mirrors the pool cap (0 = unbounded) so clients can read
/// memory pressure (#207 M2).
/// Whitespace metadata (<see cref="EndOfLine"/>, <see cref="InsertFinalNewline"/>,
/// <see cref="Utf8Bom"/>) mirrors the file's resolved .editorconfig settings so the
/// client can dispatch to the correct writer (<see cref="SourceFileWriter.WriteAsync"/>
/// vs. <see cref="SourceFileWriter.WriteFinalizedAsync"/>) without re-resolving the
/// config. <see cref="Deferred"/> is non-null only on <c>op:remove-workspace</c>
/// responses; <c>true</c> when active leases prevented immediate eviction and the
/// session was marked for eviction instead. Null / default values are omitted from the
/// wire format.
/// </summary>
public sealed record DaemonResponse(
    [property: JsonPropertyName("deferred")] bool? Deferred,
    [property: JsonPropertyName("endOfLine")] string? EndOfLine,
    [property: JsonPropertyName("error")] string? Error,
    [property: JsonPropertyName("evictions")] long? Evictions,
    [property: JsonPropertyName("files")] int? Files,
    [property: JsonPropertyName("identity")] string? Identity,
    [property: JsonPropertyName("insertFinalNewline")] bool? InsertFinalNewline,
    [property: JsonPropertyName("loadedAt")] string? LoadedAt,
    [property: JsonPropertyName("maxSessions")] int? MaxSessions,
    [property: JsonPropertyName("sessions")] WorkspaceSessionInfo[]? Sessions,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("utf8Bom")] bool? Utf8Bom,
    [property: JsonPropertyName("verifyMismatches")] long? VerifyMismatches,
    [property: JsonPropertyName("verifySampled")] long? VerifySampled,
    [property: JsonPropertyName("workspace")] string? Workspace)
{
    /// <summary>
    /// The exit code of an <c>op:"run"</c> request, on its closing <c>ok</c> response.
    /// </summary>
    [JsonPropertyName("exitCode")]
    public int? ExitCode { get; init; }

    /// <summary>
    /// The <see cref="DaemonStreamName"/> an <c>output</c> response's text was written to.
    /// </summary>
    [JsonPropertyName("stream")]
    public string? Stream { get; init; }

    /// <summary>
    /// An errored response that says what went wrong.
    /// </summary>
    public static DaemonResponse Errored(
        string error)
        => OfStatus(DaemonStatus.Errored) with
        {
            Error = error
        };

    /// <summary>
    /// A response that carries <paramref name="status"/> and nothing else; a caller adds
    /// fields with <c>with</c>.
    /// </summary>
    public static DaemonResponse OfStatus(
        string status)
        => new(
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
            Status: status,
            Text: null,
            Utf8Bom: null,
            VerifyMismatches: null,
            VerifySampled: null,
            Workspace: null);
}

/// <summary>
/// Per-workspace session info for the <c>op:list-sessions</c> response. Mirrors the
/// internal <see cref="WorkspaceSessionSnapshot"/> at the wire boundary so the public
/// protocol does not leak the daemon-internal pool type. Order in the
/// <see cref="DaemonResponse.Sessions"/> array follows the pool's LRU head→tail
/// (most-recently-acquired first).
/// </summary>
public sealed record WorkspaceSessionInfo(
    [property: JsonPropertyName("lastAcquiredAt")] string? LastAcquiredAt,
    [property: JsonPropertyName("leaseCount")] int LeaseCount,
    [property: JsonPropertyName("loadedAt")] string? LoadedAt,
    [property: JsonPropertyName("markedForEviction")] bool MarkedForEviction,
    [property: JsonPropertyName("trackedFileCount")] int TrackedFileCount,
    [property: JsonPropertyName("workspaceRoot")] string WorkspaceRoot);

/// <summary>
/// Source-generated JSON context for <see cref="DaemonRequest"/> and
/// <see cref="DaemonResponse"/>. Keeps serialization AOT-safe: no reflection,
/// no <c>RequiresDynamicCode</c>, no IL3050 warnings.
/// </summary>
[JsonSerializable(typeof(DaemonRequest))]
[JsonSerializable(typeof(DaemonResponse))]
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true,
    WriteIndented = false)]
internal sealed partial class DaemonJsonContext
    : JsonSerializerContext;

/// <summary>
/// Newline-delimited JSON serialization for daemon requests and responses.
/// Uses source-generated context to remain AOT-compatible and fast.
/// </summary>
public static class DaemonSerializer
{
    /// <summary>
    /// Deserializes a request from a single JSON line.
    /// Returns null when the line is null, empty, or malformed.
    /// </summary>
    public static DaemonRequest? DeserializeRequest(
        string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        try
        {
            return JsonSerializer
                .Deserialize(
                    line,
                    DaemonJsonContext
                        .Default
                        .DaemonRequest);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Deserializes a response from a single JSON line.
    /// Returns null when the line is null, empty, or malformed.
    /// </summary>
    public static DaemonResponse? DeserializeResponse(
        string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        try
        {
            return JsonSerializer
                .Deserialize(
                    line,
                    DaemonJsonContext
                        .Default
                        .DaemonResponse);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Serializes a request to a single JSON line (no trailing newline).
    /// </summary>
    public static string SerializeRequest(
        DaemonRequest daemonRequest)
        => JsonSerializer
            .Serialize(
                daemonRequest,
                DaemonJsonContext
                    .Default
                    .DaemonRequest);

    /// <summary>
    /// Serializes a response to a single JSON line (no trailing newline).
    /// </summary>
    public static string SerializeResponse(
        DaemonResponse daemonResponse)
        => JsonSerializer
            .Serialize(
                daemonResponse,
                DaemonJsonContext
                    .Default
                    .DaemonResponse);
}
