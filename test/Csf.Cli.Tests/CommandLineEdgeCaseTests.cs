using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the parser's edge cases: an admin verb without its value, the unit-carrying
/// <c>--session-idle</c> disable tokens, <c>--workspace</c> inside and outside daemon mode,
/// <c>--no-workspace</c> and <c>--workspace</c> together, the admin-verb exclusivity pairs the
/// other tests leave out, <c>--json</c> on the add/remove verbs, and fractional or negative
/// durations. Each refusal asserts the message the user reads, not only the exception type.
/// </summary>
public class CommandLineEdgeCaseTests
{
    [Fact]
    public void AddWorkspace_Followed_By_A_Flag_Requires_A_Root()
    {
        // The next argument starts with '-', so it is a flag and not the verb's value.
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--add-workspace",
                                "--json",
                            ]));

        Assert
            .Contains(
                "Option --add-workspace requires a workspace root path",
                argumentException
                    .Message);
    }

    [Fact]
    public void AddWorkspace_With_RemoveWorkspace_Names_Both_Verbs()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--add-workspace",
                                "/one",
                                "--remove-workspace",
                                "/two",
                            ]));

        Assert
            .Contains(
                "Admin verbs are mutually exclusive; got: --add-workspace, --remove-workspace",
                argumentException
                    .Message);
    }

    [Fact]
    public void AddWorkspace_Without_A_Value_Requires_A_Root()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--add-workspace",
                            ]));

        Assert
            .Contains(
                "Option --add-workspace requires a workspace root path",
                argumentException
                    .Message);
    }

    [Fact]
    public void IdleTimeout_Accepts_A_Fractional_Hour()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--idle-timeout",
                        "1.5h",
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromMinutes(
                        90),
                commandLineOptions
                    .IdleTimeout);
    }

    [Fact]
    public void IdleTimeout_Negative_Value_Reads_As_A_Flag()
    {
        // "-5s" starts with '-', so the parser sees a flag where the value should be and
        // refuses the option as valueless; the duration parser's "Invalid" message is never
        // reached from the command line.
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--idle-timeout",
                                "-5s",
                            ]));

        Assert
            .Contains(
                "Option --idle-timeout requires a value (e.g. 30s, 5m, 2h)",
                argumentException
                    .Message);

        Assert
            .DoesNotContain(
                "Invalid",
                argumentException
                    .Message);
    }

    [Fact]
    public void Json_With_AddWorkspace_Is_Taken()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--json",
                        "--add-workspace",
                        "/one",
                    ]);

        Assert
            .True(
                commandLineOptions
                    .EmitJson);

        Assert
            .Equal(
                "/one",
                commandLineOptions
                    .DaemonAddWorkspace);
    }

    [Fact]
    public void Json_With_RemoveWorkspace_Is_Taken()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--remove-workspace",
                        "/one",
                        "--json",
                    ]);

        Assert
            .True(
                commandLineOptions
                    .EmitJson);

        Assert
            .Equal(
                "/one",
                commandLineOptions
                    .DaemonRemoveWorkspace);
    }

    [Fact]
    public void NoWorkspace_After_Workspace_Wins()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "--workspace",
                        "--no-workspace",
                        "file.cs",
                    ]);

        Assert
            .False(
                commandLineOptions
                    .UseWorkspace);

        Assert
            .Equal(
                [
                    "file.cs"
                ],
                commandLineOptions
                    .Paths);
    }

    [Fact]
    public void RemoveWorkspace_Followed_By_A_Flag_Requires_A_Root()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--remove-workspace",
                                "--json",
                            ]));

        Assert
            .Contains(
                "Option --remove-workspace requires a workspace root path",
                argumentException
                    .Message);
    }

    [Fact]
    public void RemoveWorkspace_Without_A_Value_Requires_A_Root()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--remove-workspace",
                            ]));

        Assert
            .Contains(
                "Option --remove-workspace requires a workspace root path",
                argumentException
                    .Message);
    }

    [Fact]
    public void SessionIdle_Accepts_A_Fractional_Minute()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "0.5m",
                    ]);

        Assert
            .Equal(
                TimeSpan
                    .FromSeconds(
                        30),
                commandLineOptions
                    .SessionIdle);
    }

    [Fact]
    public void SessionIdle_Negative_Value_Reads_As_A_Flag()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--session-idle",
                                "-5s",
                            ]));

        Assert
            .Contains(
                "Option --session-idle requires a value (e.g. 30s, 5m, 2h, or 0 to disable)",
                argumentException
                    .Message);
    }

    [Fact]
    public void SessionIdle_Zero_Hours_Disables_Eviction()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "0h",
                    ]);

        Assert
            .Equal(
                TimeSpan.Zero,
                commandLineOptions
                    .SessionIdle);
    }

    [Fact]
    public void SessionIdle_Zero_Minutes_Disables_Eviction()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--session-idle",
                        "0m",
                    ]);

        Assert
            .Equal(
                TimeSpan.Zero,
                commandLineOptions
                    .SessionIdle);
    }

    [Fact]
    public void SessionIdle_Zero_With_A_Fraction_Is_Not_A_Disable_Token()
    {
        // Only the exact tokens 0, 0s, 0m and 0h disable eviction; any other spelling of
        // zero goes through the duration parser, which refuses a non-positive value.
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--session-idle",
                                "0.0s",
                            ]));

        Assert
            .Contains(
                "Invalid --session-idle value: '0.0s'",
                argumentException
                    .Message);
    }

    [Fact]
    public void Status_With_RemoveWorkspace_Names_Both_Verbs()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--status",
                                "--remove-workspace",
                                "/one",
                            ]));

        Assert
            .Contains(
                "Admin verbs are mutually exclusive; got: --status, --remove-workspace",
                argumentException
                    .Message);
    }

    [Fact]
    public void Stop_With_RemoveWorkspace_Names_Both_Verbs()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--stop",
                                "--remove-workspace",
                                "/one",
                            ]));

        Assert
            .Contains(
                "Admin verbs are mutually exclusive; got: --stop, --remove-workspace",
                argumentException
                    .Message);
    }

    [Fact]
    public void Three_Admin_Verbs_Are_All_Named_In_Fixed_Order()
    {
        // The message lists the verbs in the parser's fixed order (--status, --stop,
        // --add-workspace, --remove-workspace), not in the order they were given.
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () => CommandLineOptions
                        .Parse(
                            [
                                "daemon",
                                "--add-workspace",
                                "/one",
                                "--stop",
                                "--status",
                            ]));

        Assert
            .Contains(
                "Admin verbs are mutually exclusive; got: --status, --stop, --add-workspace",
                argumentException
                    .Message);
    }

    [Fact]
    public void Workspace_After_NoWorkspace_Wins()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "--no-workspace",
                        "--workspace",
                        "file.cs",
                    ]);

        Assert
            .True(
                commandLineOptions
                    .UseWorkspace);

        Assert
            .Equal(
                [
                    "file.cs"
                ],
                commandLineOptions
                    .Paths);
    }

    [Fact]
    public void Workspace_Alone_In_Daemon_Mode_Appends_No_Root()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--workspace",
                    ]);

        Assert
            .Empty(
                commandLineOptions
                    .WorkspaceRoots);

        Assert
            .True(
                commandLineOptions
                    .UseWorkspace);
    }

    [Fact]
    public void Workspace_Followed_By_A_Flag_In_Daemon_Mode_Appends_No_Root()
    {
        // The flag after --workspace is parsed as itself, not taken as a root.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--workspace",
                        "--session-idle",
                        "5m",
                    ]);

        Assert
            .Empty(
                commandLineOptions
                    .WorkspaceRoots);

        Assert
            .Equal(
                TimeSpan
                    .FromMinutes(
                        5),
                commandLineOptions
                    .SessionIdle);
    }

    [Fact]
    public void Workspace_Outside_Daemon_Mode_Leaves_The_Next_Argument_In_Paths()
    {
        // A root is only consumed in daemon mode; in a format run the flag is a bare
        // switch and what follows it is a path to format.
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "--workspace",
                        "/one",
                        "file.cs",
                    ]);

        Assert
            .True(
                commandLineOptions
                    .UseWorkspace);

        Assert
            .Empty(
                commandLineOptions
                    .WorkspaceRoots);

        Assert
            .Equal(
                [
                    "/one",
                    "file.cs"
                ],
                commandLineOptions
                    .Paths);
    }
}
