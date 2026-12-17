using System.Text.Json;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf daemon --add-workspace</c> as a user runs it: a relative folder means the one under
/// the folder csf runs in, whatever folder the daemon was started from, and a folder that
/// does not load leaves no session behind.
/// </summary>
[Collection("DaemonParity")]
public sealed class DaemonAdminProcessTests
    : IAsyncLifetime
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-admin-")
            .FullName;

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    [Fact]
    public async Task A_Folder_That_Does_Not_Load_Leaves_No_Session()
    {
        var added
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--add-workspace",
                        "no-such-folder"
                    ],
                    RuntimeDirectory);

        Assert
            .Equal(
                1,
                added
                    .ExitCode);

        Assert
            .Empty(
                await SessionRootsAsync());
    }

    [Fact]
    public async Task A_Relative_Folder_Is_The_One_Under_The_Folder_Csf_Runs_In()
    {
        var work
            = Path
                .Combine(
                    _root,
                    "work");

        var project
            = Path
                .Combine(
                    work,
                    "proj");

        Directory
            .CreateDirectory(
                project);

        await File
            .WriteAllTextAsync(
                Path
                    .Combine(
                        project,
                        "P.csproj"),
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>""");

        await File
            .WriteAllTextAsync(
                Path
                    .Combine(
                        project,
                        "A.cs"),
                "namespace N;\n\npublic class A\n{\n}\n");

        // The daemon starts from another folder than the one the workspace is added from: a
        // run there starts it (--status starts none).
        var startFile
            = Path
                .Combine(
                    _root,
                    "Start.cs");

        await File
            .WriteAllTextAsync(
                startFile,
                "namespace N;\n\npublic class Start\n{\n}\n");

        var started
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        startFile
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                started.ExitCode == 0
                    && !started
                        .StandardError
                        .Contains(
                            "daemon unavailable",
                            StringComparison.Ordinal),
                started
                    .ToString());

        var added
            = await CsfProcess
                .RunAsync(
                    work,
                    [
                        "daemon",
                        "--add-workspace",
                        "proj"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                added.ExitCode == 0,
                added
                    .ToString());

        // The session is the one a run over the folder uses: keyed by its project, as the
        // folder holds no solution.
        Assert
            .Equal(
                [
                    Path
                        .Combine(
                            project,
                            "P.csproj")
                ],
                await SessionRootsAsync());
    }

    // The workspace keys the daemon lists, as `csf daemon --status --json` prints them.
    private async Task<IReadOnlyList<string>> SessionRootsAsync()
    {
        var status
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--status",
                        "--json"
                    ],
                    RuntimeDirectory);

        Assert
            .True(
                status.ExitCode == 0,
                status
                    .ToString());

        using var document
            = JsonDocument
                .Parse(
                    status
                        .StandardOutput
                        .Replace(
                            "<copy>",
                            _root,
                            StringComparison.Ordinal));

        return document
            .RootElement
            .TryGetProperty(
                "sessions",
                out var sessions)
            && sessions.ValueKind == JsonValueKind.Array
            ? [
                ..sessions
                    .EnumerateArray()
                    .Select(
                        session => session
                            .GetProperty(
                                "workspaceRoot")
                            .GetString()!)
            ]
            : [];
    }

    public async Task DisposeAsync()
    {
        try
        {
            await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--stop"
                    ],
                    RuntimeDirectory);
        }
        catch (TimeoutException)
        {
            // Nothing more to stop.
        }

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    public Task InitializeAsync()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Removing_A_Folder_That_Was_Never_Added_Is_An_Error_That_Names_It()
    {
        // Audit DM12 (2026-12-13): the daemon answered "removed workspace" for a folder it
        // had never loaded.
        var neverAdded
            = Path
                .Combine(
                    _root,
                    "never-added");

        Directory
            .CreateDirectory(
                neverAdded);

        var removed
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "daemon",
                        "--remove-workspace",
                        neverAdded
                    ],
                    RuntimeDirectory);

        Assert
            .Equal(
                1,
                removed
                    .ExitCode);

        Assert
            .Contains(
                "no warm session for workspace <copy>/never-added",
                removed
                    .StandardError);

        Assert
            .DoesNotContain(
                "removed",
                removed
                    .StandardOutput);
    }
}
