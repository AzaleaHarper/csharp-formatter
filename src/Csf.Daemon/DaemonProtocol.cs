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

    public const string Shutdown
        = "shutdown";
}

/// <summary>
/// Response status values the daemon returns.
/// </summary>
public static class DaemonStatus
{
    public const string Changed
        = "changed";

    public const string Errored
        = "errored";

    public const string NoChange
        = "nochange";

    public const string Ok
        = "ok";
}

/// <summary>
/// A request the client sends to the daemon over the socket (one JSON object per line).
/// <see cref="Check"/> mirrors <c>--check</c>: true means report whether the file would
/// change without writing it. <see cref="Op"/> is one of the <see cref="DaemonOp"/>
/// constants. <see cref="Path"/> is the absolute path of the file to format
/// (only meaningful for <c>op:"format"</c>).
/// </summary>
public sealed record DaemonRequest(
    [property: JsonPropertyName("check")] bool Check,
    [property: JsonPropertyName("op")] string Op,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("workspace")] string? Workspace);

/// <summary>
/// A response the daemon sends back (one JSON object per line).
/// For <c>op:"format"</c>: <see cref="Status"/> is <c>changed</c>, <c>nochange</c>,
/// or <c>errored</c>; <see cref="Text"/> carries the formatted source (non-null when
/// changed/nochange and the client should write/compare it); <see cref="Error"/> is
/// non-null on <c>errored</c>.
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
    [property: JsonPropertyName("workspace")] string? Workspace);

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
