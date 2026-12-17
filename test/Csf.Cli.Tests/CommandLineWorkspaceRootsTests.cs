using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The repeatable <c>--workspace &lt;root&gt;</c> flag of <c>csf daemon</c>: each occurrence
/// appends its root to <see cref="CommandLineOptions.WorkspaceRoots"/> in the order given, which
/// is what a multi-workspace daemon pre-warms.
/// </summary>
public class CommandLineWorkspaceRootsTests
{
    private static readonly string[] ExpectedRoots
        =
        [
            "/foo",
            "/bar",
            "/baz",
        ];

    [Fact]
    public void Repeated_Workspace_Flag_Appends_To_WorkspaceRoots()
    {
        var commandLineOptions
            = CommandLineOptions.Parse(
                [
                    "daemon",
                    "--workspace",
                    "/foo",
                    "--workspace",
                    "/bar",
                    "--workspace",
                    "/baz",
                ]);

        Assert.Equal(
            ExpectedRoots,
            commandLineOptions
                .WorkspaceRoots
                .ToArray());
    }
}
