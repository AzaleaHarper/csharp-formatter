using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Protocol round-trip tests: serialize → deserialize → assert equality.
/// Covers well-formed requests/responses and malformed-line handling.
/// </summary>
public class DaemonProtocolTests
{
    [Fact]
    public void DaemonRequest_Run_Over_Standard_Input_Carries_The_Source()
    {
        DaemonRequest original
            = new(
                Op: DaemonOp.Run,
                Workspace: null)
            {
                Arguments =
                [
                    "--stdin",
                    "a.cs"
                ],
                Files =
                [
                    "/w/a.cs"
                ],
                Source = "class A\n{\n}\n",
                WorkingDirectory = "/w",
            };

        var roundTripped
            = DaemonSerializer
                .DeserializeRequest(
                    DaemonSerializer
                        .SerializeRequest(
                            original));

        Assert
            .NotNull(
                roundTripped);

        Assert
            .Equal(
                original
                    .Source,
                roundTripped
                    .Source);

        Assert
            .Null(
                DaemonSerializer
                    .DeserializeRequest(
                        DaemonSerializer
                            .SerializeRequest(
                                DaemonRequest
                                    .Control(
                                        DaemonOp.Ping)))
                    ?.Source);
    }

    // --- Response serialization ---
    [Fact]
    public void DaemonResponse_ListSessions_RoundTrip()
    {
        DaemonResponse original
            = new(
                Deferred: null,
                Error: null,
                Evictions: null,
                Files: null,
                Identity: null,
                LoadedAt: null,
                MaxSessions: null,
                Sessions: [
                    new WorkspaceSessionInfo(
                        LastAcquiredAt: "2026-05-31T14:23:11Z",
                        LeaseCount: 1,
                        LoadedAt: "2026-05-31T14:23:11Z",
                        MarkedForEviction: false,
                        TrackedFileCount: 1342,
                        WorkspaceRoot: "/abs/foo"),
                    new WorkspaceSessionInfo(
                        LastAcquiredAt: "2026-05-31T14:20:05Z",
                        LeaseCount: 0,
                        LoadedAt: "2026-05-31T14:20:05Z",
                        MarkedForEviction: true,
                        TrackedFileCount: 187,
                        WorkspaceRoot: "/abs/bar"),
                ],
                Status: DaemonStatus.Ok,
                Text: null,
                Workspace: null);

        var serialized
            = DaemonSerializer
                .SerializeResponse(
                    original);

        var roundTripped
            = DaemonSerializer
                .DeserializeResponse(
                    serialized);

        Assert
            .NotNull(
                roundTripped);

        Assert
            .NotNull(
                roundTripped
                    .Sessions);

        Assert
            .Equal(
                2,
                roundTripped
                    .Sessions
                    .Length);

        Assert
            .Equal(
                "/abs/foo",
                roundTripped
                    .Sessions[0]
                    .WorkspaceRoot);

        Assert
            .True(
                roundTripped
                    .Sessions[1]
                    .MarkedForEviction);
    }

    // --- Malformed input ---
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not valid json")]
    [InlineData("42")]
    public void DeserializeRequest_Returns_Null_For_Malformed_Input(
        string? line)
    {
        var daemonRequest
            = DaemonSerializer
                .DeserializeRequest(
                    line);

        Assert
            .Null(
                daemonRequest);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not valid json")]
    public void DeserializeResponse_Returns_Null_For_Malformed_Input(
        string? line)
    {
        var daemonResponse
            = DaemonSerializer
                .DeserializeResponse(
                    line);

        Assert
            .Null(
                daemonResponse);
    }

    [Fact]
    public void Errored_Response_Round_Trips()
    {
        DaemonResponse erroredResponse
            = new(
                Deferred: null,
                Error: "parse error: unexpected token",
                Evictions: null,
                Files: null,
                Identity: null,
                LoadedAt: null,
                MaxSessions: null,
                Sessions: null,
                Status: DaemonStatus.Errored,
                Text: null,
                Workspace: null);

        var line
            = DaemonSerializer
                .SerializeResponse(
                    erroredResponse);

        var deserialized
            = DaemonSerializer
                .DeserializeResponse(
                    line);

        Assert
            .NotNull(
                deserialized);

        Assert
            .Equal(
                DaemonStatus.Errored,
                deserialized
                    .Status);

        Assert
            .Equal(
                "parse error: unexpected token",
                deserialized
                    .Error);
    }

    // --- Null-field omission in serialized output ---
    [Fact]
    public void Null_Fields_Are_Omitted_From_Serialized_Request()
    {
        DaemonRequest daemonRequest
            = new(
                Op: DaemonOp.Ping,
                Workspace: null);

        var line
            = DaemonSerializer
                .SerializeRequest(
                    daemonRequest);

        // A null workspace is omitted, not serialized as "workspace":null.
        Assert
            .DoesNotContain(
                "\"workspace\"",
                line);
    }

    [Fact]
    public void Null_Fields_Are_Omitted_From_Serialized_Response()
    {
        DaemonResponse daemonResponse
            = new(
                Deferred: null,
                Error: null,
                Evictions: null,
                Files: null,
                Identity: null,
                LoadedAt: null,
                MaxSessions: null,
                Sessions: null,
                Status: DaemonStatus.Ok,
                Text: null,
                Workspace: null);

        var line
            = DaemonSerializer
                .SerializeResponse(
                    daemonResponse);

        Assert
            .DoesNotContain(
                "\"error\"",
                line);

        Assert
            .DoesNotContain(
                "\"identity\"",
                line);

        Assert
            .DoesNotContain(
                "\"text\"",
                line);
    }

    [Fact]
    public void Ping_Request_Round_Trips()
    {
        DaemonRequest pingRequest
            = new(
                Op: DaemonOp.Ping,
                Workspace: null);

        var line
            = DaemonSerializer
                .SerializeRequest(
                    pingRequest);

        var deserialized
            = DaemonSerializer
                .DeserializeRequest(
                    line);

        Assert
            .NotNull(
                deserialized);

        Assert
            .Equal(
                DaemonOp.Ping,
                deserialized
                    .Op);

        Assert
            .Null(
                deserialized
                    .Workspace);
    }

    [Fact]
    public void Ping_Response_Includes_Workspace_And_LoadedAt()
    {
        DaemonResponse pingResponse
            = new(
                Deferred: null,
                Error: null,
                Evictions: null,
                Files: 42,
                Identity: null,
                LoadedAt: "2026-05-28T00:00:00Z",
                MaxSessions: null,
                Sessions: null,
                Status: DaemonStatus.Ok,
                Text: null,
                Workspace: "/abs/root");

        var line
            = DaemonSerializer
                .SerializeResponse(
                    pingResponse);

        var deserialized
            = DaemonSerializer
                .DeserializeResponse(
                    line);

        Assert
            .NotNull(
                deserialized);

        Assert
            .Equal(
                DaemonStatus.Ok,
                deserialized
                    .Status);

        Assert
            .Equal(
                "/abs/root",
                deserialized
                    .Workspace);

        Assert
            .Equal(
                "2026-05-28T00:00:00Z",
                deserialized
                    .LoadedAt);

        Assert
            .Equal(
                42,
                deserialized
                    .Files);
    }

    [Fact]
    public void Ping_Response_Round_Trips_Identity()
    {
        DaemonResponse pingResponse
            = new(
                Deferred: null,
                Error: null,
                Evictions: null,
                Files: null,
                Identity: "abc123def456",
                LoadedAt: "2026-06-02T00:00:00Z",
                MaxSessions: null,
                Sessions: null,
                Status: DaemonStatus.Ok,
                Text: null,
                Workspace: "/abs/root");

        var line
            = DaemonSerializer
                .SerializeResponse(
                    pingResponse);

        // Wire convention: the field is named "identity" on the JSON.
        Assert
            .Contains(
                "\"identity\":\"abc123def456\"",
                line);

        var deserialized
            = DaemonSerializer
                .DeserializeResponse(
                    line);

        Assert
            .NotNull(
                deserialized);

        Assert
            .Equal(
                "abc123def456",
                deserialized
                    .Identity);
    }

    [Fact]
    public void Shutdown_Request_Round_Trips()
    {
        DaemonRequest shutdownRequest
            = new(
                Op: DaemonOp.Shutdown,
                Workspace: null);

        var line
            = DaemonSerializer
                .SerializeRequest(
                    shutdownRequest);

        var deserialized
            = DaemonSerializer
                .DeserializeRequest(
                    line);

        Assert
            .NotNull(
                deserialized);

        Assert
            .Equal(
                DaemonOp.Shutdown,
                deserialized
                    .Op);
    }
}
