using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf --staged</c> and <c>csf --since</c> as a user runs them: the exit codes, what is
/// reported, and the silence of a run that finds nothing.
/// </summary>
public sealed class ChangedFilesProcessTests
    : IDisposable
{
    private const string UnformattedSource
        = "public class C{public void M(){}}";

    private readonly TempGitRepository _repository
        = new();

    private readonly string _runtimeDirectory
        = Directory
            .CreateTempSubdirectory(
                "csf-changed-rt-")
            .FullName;

    public ChangedFilesProcessTests()
    {
        _repository
            .Write(
                "A.cs",
                "public class A\n{\n}\n");

        _repository
            .Stage(
                ".");

        _repository
            .Commit(
                "base");
    }

    [Fact]
    public async Task A_Path_Outside_A_Repository_Exits_3()
    {
        var run
            = await RunAsync(
                "--no-daemon",
                "--check",
                "--staged",
                _runtimeDirectory);

        Assert
            .True(
                run.ExitCode == 3,
                run
                    .ToString());

        Assert
            .Contains(
                "not in a git repository",
                run
                    .StandardError,
                StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Revision_That_Starts_With_A_Dash_Is_Refused_And_Writes_Nothing()
    {
        var run
            = await RunAsync(
                "--no-daemon",
                "--check",
                "--since",
                "--output=written-by-git");

        Assert
            .True(
                run.ExitCode == 3,
                run
                    .ToString());

        Assert
            .NotEqual(
                "",
                run
                    .StandardError);

        Assert
            .False(
                File
                    .Exists(
                        _repository
                            .Path(
                                "written-by-git")));
    }

    [Fact]
    public async Task Check_Over_The_Staged_Files_Reports_The_Unformatted_One()
    {
        _repository
            .Write(
                "B.cs",
                UnformattedSource);

        _repository
            .Stage(
                "B.cs");

        var run
            = await RunAsync(
                "--no-daemon",
                "--check",
                "--staged");

        Assert
            .True(
                run.ExitCode == 1,
                run
                    .ToString());

        Assert
            .Equal(
                "would format: <copy>/B.cs\n",
                run
                    .StandardOutput);
    }

    public void Dispose()
    {
        _repository
            .Dispose();

        Directory
            .Delete(
                _runtimeDirectory,
                recursive: true);
    }

    [Fact]
    public async Task Nothing_Staged_Is_Silent_And_Exits_0()
    {
        var run
            = await RunAsync(
                "--no-daemon",
                "--staged");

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
    public async Task Since_Formats_The_Changed_File_In_Place()
    {
        _repository
            .Write(
                "A.cs",
                UnformattedSource);

        var run
            = await RunAsync(
                "--no-daemon",
                "--since",
                "HEAD");

        Assert
            .True(
                run.ExitCode == 0,
                run
                    .ToString());

        Assert
            .NotEqual(
                UnformattedSource,
                await File
                    .ReadAllTextAsync(
                        _repository
                            .Path(
                                "A.cs")));
    }

    [Fact]
    public async Task The_Index_A_Hook_Is_Given_Is_The_One_Read()
    {
        // git commit -a runs its hooks against a temporary index named by GIT_INDEX_FILE;
        // a csf that read the real index instead would miss what the commit holds.
        var temporaryIndex
            = _repository
                .Path(
                    "temp-index");

        File
            .Copy(
                _repository
                    .Path(
                        ".git/index"),
                temporaryIndex);

        Dictionary<string, string> hookEnvironment
            = new()
            {
                ["GIT_INDEX_FILE"] = temporaryIndex,
            };

        _repository
            .Write(
                "A.cs",
                UnformattedSource);

        _repository
            .Git(
                hookEnvironment,
                "add",
                "--",
                "A.cs");

        var inHook
            = await CsfProcess
                .RunAsync(
                    _repository
                        .Root,
                    [
                        "--no-daemon",
                        "--check",
                        "--staged"
                    ],
                    _runtimeDirectory,
                    hookEnvironment);

        Assert
            .True(
                inHook.ExitCode == 1,
                inHook
                    .ToString());

        var outside
            = await RunAsync(
                "--no-daemon",
                "--check",
                "--staged");

        Assert
            .True(
                outside.ExitCode == 0,
                outside
                    .ToString());
    }

    private Task<CsfRun> RunAsync(
        params string[] arguments)
        => CsfProcess
            .RunAsync(
                _repository
                    .Root,
                arguments,
                _runtimeDirectory);
}
