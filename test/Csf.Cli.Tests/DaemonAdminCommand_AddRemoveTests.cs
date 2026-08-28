using Xunit;

namespace Csf.Cli.Tests;

public class DaemonAdminCommand_AddRemoveTests
{
    [Fact]
    public void AddWorkspaceFlag_InDaemonMode_PopulatesDaemonAddWorkspace()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--add-workspace",
                        "/some/path",
                    ]);

        Assert
            .Equal(
                "/some/path",
                commandLineOptions.DaemonAddWorkspace);

        Assert
            .Null(
                commandLineOptions.DaemonRemoveWorkspace);

        Assert
            .False(
                commandLineOptions.DaemonStatus);
    }

    [Fact]
    public void AddWorkspace_OutsideDaemonMode_RejectsAtParseTime()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "--add-workspace",
                                    "/some/path",
                                ]));

        Assert
            .Contains(
                "only valid with the 'daemon' subcommand",
                argumentException.Message);
    }

    [Fact]
    public void AdminVerbs_MutuallyExclusive_RejectsAtParseTime()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "daemon",
                                    "--status",
                                    "--add-workspace",
                                    "/some/path",
                                ]));

        Assert
            .Contains(
                "mutually exclusive",
                argumentException.Message);
    }

    [Fact]
    public void RemoveWorkspace_OutsideDaemonMode_RejectsAtParseTime()
    {
        var argumentException
            = Assert
                .Throws<ArgumentException>(
                    () =>
                        CommandLineOptions
                            .Parse(
                                [
                                    "--remove-workspace",
                                    "/some/path",
                                ]));

        Assert
            .Contains(
                "only valid with the 'daemon' subcommand",
                argumentException.Message);
    }
}
