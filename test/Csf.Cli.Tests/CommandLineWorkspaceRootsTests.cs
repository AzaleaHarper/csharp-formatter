using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Parser tests for the repeatable <c>--workspace &lt;root&gt;</c> flag on the
/// <c>csf daemon</c> subcommand. Confirms that passing <c>--workspace</c> multiple
/// times appends each root to <see cref="CommandLineOptions.WorkspaceRoots"/> in
/// declaration order — the surface a multi-workspace daemon pre-warm relies on
/// (#207 M1 §2.4).
/// </summary>
public class CommandLineWorkspaceRootsTests
{
    private static readonly string[] ExpectedRoots
        =
        {
            "/foo",
            "/bar",
            "/baz",
        };

    [Fact]
    public void Repeated_Workspace_Flag_Appends_To_WorkspaceRoots()
    {
        var commandLineOptions
            = CommandLineOptions
                .Parse(
                    [
                        "daemon",
                        "--workspace",
                        "/foo",
                        "--workspace",
                        "/bar",
                        "--workspace",
                        "/baz"
                    ]);

        Assert
            .Equal(
                ExpectedRoots,
                commandLineOptions
                    .WorkspaceRoots
                    .ToArray());
    }
}
