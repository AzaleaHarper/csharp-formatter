using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The exit codes a user sees from the csf binary, end to end: 3 for a bad option or a path
/// that is not there, 0 with "no files found" for a folder with nothing to format, 1 from
/// <c>--check</c> when a file would change and 0 once it would not, and 0 with the version
/// line from <c>--version</c>. Every run here stays in-process (<c>--no-daemon</c>, or an exit
/// before file discovery), so none of them starts a daemon.
/// </summary>
public sealed class ProgramExitCodeProcessTests
    : IDisposable
{
    // The input from golden case 020-method-empty: a single line csf expands to a multi-line
    // member, so "the file would change" is unambiguous.
    private const string UnformattedSource
        = "public class C{public void M(){}}";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-exit-")
            .FullName;

    public ProgramExitCodeProcessTests()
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
    public async Task A_Folder_With_No_Source_Files_Exits_0_And_Says_No_Files_Found()
    {
        var run
            = await RunAsync(
                "--no-daemon",
                ".");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .Contains(
                "no files found",
                run
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Empty(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }

    [Fact]
    public async Task A_Path_That_Is_Not_There_Exits_3_And_Names_It()
    {
        var run
            = await RunAsync(
                "--no-daemon",
                "Missing.cs");

        Assert
            .True(
                run.ExitCode == 3,
                run
                    .ToString());

        Assert
            .Contains(
                "Path not found: Missing.cs",
                run
                    .StandardError,
                StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_Unknown_Option_Exits_3_And_Names_It()
    {
        var run
            = await RunAsync(
                "--bogus",
                "File.cs");

        Assert
            .True(
                run.ExitCode == 3,
                run
                    .ToString());

        Assert
            .Contains(
                "Unknown option: --bogus",
                run
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Empty(
                run
                    .StandardOutput);
    }

    [Fact]
    public async Task Check_Exits_1_On_Drift_Without_Writing_And_0_Once_Formatted()
    {
        var file
            = Path
                .Combine(
                    Work,
                    "File.cs");

        await File
            .WriteAllTextAsync(
                file,
                UnformattedSource);

        var drift
            = await RunAsync(
                "--no-daemon",
                "--no-workspace",
                "--check",
                "File.cs");

        Assert
            .True(
                drift.ExitCode == 1,
                drift
                    .ToString());

        Assert
            .Equal(
                UnformattedSource,
                await File
                    .ReadAllTextAsync(
                        file));

        var format
            = await RunAsync(
                "--no-daemon",
                "--no-workspace",
                "File.cs");

        Assert
            .True(
                format.ExitCode == 0,
                format
                    .ToString());

        Assert
            .NotEqual(
                UnformattedSource,
                await File
                    .ReadAllTextAsync(
                        file));

        var clean
            = await RunAsync(
                "--no-daemon",
                "--no-workspace",
                "--check",
                "File.cs");

        Assert
            .True(
                clean.ExitCode == 0,
                clean
                    .ToString());

        Assert
            .Empty(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }

    public void Dispose()
    {
        DaemonProcesses
            .Kill(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    [Fact]
    public async Task Help_Exits_0_And_Prints_The_Usage()
    {
        var run
            = await RunAsync(
                "--help");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .Contains(
                "USAGE:",
                run
                    .StandardOutput,
                StringComparison.Ordinal);

        Assert
            .Empty(
                run
                    .StandardError);
    }

    [Fact]
    public async Task Version_Exits_0_And_Prints_Csf_And_The_Version()
    {
        var run
            = await RunAsync(
                "--version");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        // The build names itself 0.0.1 or, in a clone, 0.0.1+<commit>; either way one line
        // on stdout and nothing on stderr.
        Assert
            .Matches(
                @"^csf 0\.0\.1(\+\S+)?\r?\n$",
                run
                    .StandardOutput);

        Assert
            .Empty(
                run
                    .StandardError);
    }

    private Task<CsfRun> RunAsync(
        params string[] arguments)
        => CsfProcess
            .RunAsync(
                Work,
                arguments,
                RuntimeDirectory);
}
