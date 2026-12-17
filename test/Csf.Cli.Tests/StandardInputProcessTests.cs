using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf --stdin &lt;path&gt;</c> in csf's own process: the formatted text and nothing else
/// on stdout, the diagnostics on stderr, and <c>--check</c>'s exit codes.
/// </summary>
public sealed class StandardInputProcessTests
    : IDisposable
{
    private const string FormattedSource
        = "public class C\n{\n    public void M() { }\n}\n";

    private const string UnformattedSource
        = "public class C{public void M(){}}";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-stdin-")
            .FullName;

    public StandardInputProcessTests()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        Directory
            .CreateDirectory(
                Work);
    }

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    [Fact]
    public async Task A_Parse_Error_Goes_To_Stderr_And_Exits_2()
    {
        var run
            = await RunAsync(
                "class {{{",
                "--no-daemon",
                "--stdin",
                "C.cs");

        Assert
            .True(
                run.ExitCode == 2,
                run
                    .ToString());

        Assert
            .Equal(
                "",
                run
                    .StandardOutput);

        Assert
            .Contains(
                "error: <copy>/C.cs: parse error",
                run
                    .StandardError,
                StringComparison.Ordinal);
    }

    [Fact]
    public async Task Check_Exits_0_For_Formatted_Input_And_Prints_Nothing()
    {
        var run
            = await RunAsync(
                FormattedSource,
                "--no-daemon",
                "--check",
                "--stdin",
                "C.cs");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .Equal(
                "",
                $"{run.StandardOutput}{run.StandardError}");
    }

    [Fact]
    public async Task Check_Exits_1_For_Unformatted_Input_And_Prints_Nothing()
    {
        var run
            = await RunAsync(
                UnformattedSource,
                "--no-daemon",
                "--check",
                "--stdin",
                "C.cs");

        Assert
            .True(
                run.ExitCode == 1,
                run
                    .ToString());

        Assert
            .Equal(
                "",
                $"{run.StandardOutput}{run.StandardError}");
    }

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    [Fact]
    public async Task Formatted_Input_Comes_Back_As_It_Came()
    {
        var run
            = await RunAsync(
                FormattedSource,
                "--no-daemon",
                "--stdin",
                "C.cs");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .Equal(
                FormattedSource,
                run
                    .StandardOutput);
    }

    [Fact]
    public async Task Input_Is_Formatted_To_Stdout_And_The_File_Is_Not_Written()
    {
        var run
            = await RunAsync(
                UnformattedSource,
                "--no-daemon",
                "--stdin",
                "C.cs");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .Equal(
                FormattedSource,
                run
                    .StandardOutput);

        Assert
            .Equal(
                "",
                run
                    .StandardError);

        Assert
            .False(
                File
                    .Exists(
                        Path
                            .Combine(
                                Work,
                                "C.cs")));
    }

    [Fact]
    public async Task The_Input_Stands_For_The_File_Whatever_The_File_Holds()
    {
        await File
            .WriteAllTextAsync(
                Path
                    .Combine(
                        Work,
                        "C.cs"),
                "public class Other\n{\n}\n");

        var run
            = await RunAsync(
                UnformattedSource,
                "--no-daemon",
                "--stdin",
                "C.cs");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .Equal(
                FormattedSource,
                run
                    .StandardOutput);

        Assert
            .Equal(
                "public class Other\n{\n}\n",
                await File
                    .ReadAllTextAsync(
                        Path
                            .Combine(
                                Work,
                                "C.cs")));
    }

    private Task<CsfRun> RunAsync(
        string standardInput,
        params string[] arguments)
        => CsfProcess
            .RunAsync(
                Work,
                arguments,
                RuntimeDirectory,
                standardInput: standardInput);
}
