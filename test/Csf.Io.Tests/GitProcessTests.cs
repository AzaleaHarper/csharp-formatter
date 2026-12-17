using System.Diagnostics;
using Xunit;

namespace Csf.Io.Tests;

public sealed class GitProcessTests
    : IDisposable
{
    private readonly string _repository;

    public GitProcessTests()
    {
        _repository
            = Directory
                .CreateTempSubdirectory(
                    "csf-git-process-")
                .FullName;

        Assert
            .True(
                GitProcess
                    .Run(
                        null,
                        TimeSpan
                            .FromSeconds(
                                30),
                        _repository,
                        "init",
                        "--quiet")
                    ?.Succeeded);
    }

    [Fact]
    public void A_Git_That_Does_Not_Finish_In_Time_Is_Ended()
    {
        var stopwatch
            = Stopwatch.StartNew();

        var result
            = GitProcess
                .Run(
                    null,
                    TimeSpan
                        .FromMilliseconds(
                            500),
                    _repository,
                    "-c",
                    "alias.pause=!sleep 20",
                    "pause");

        Assert
            .NotNull(
                result);

        Assert
            .True(
                result
                    .TimedOut);

        Assert
            .False(
                result
                    .Succeeded);

        Assert
            .True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public void A_Git_That_Fails_Gives_Its_Exit_Code_And_Its_Error()
    {
        var result
            = GitProcess
                .Run(
                    null,
                    TimeSpan
                        .FromSeconds(
                            30),
                    _repository,
                    "show",
                    "no-such-branch");

        Assert
            .NotNull(
                result);

        Assert
            .NotEqual(
                0,
                result
                    .ExitCode);

        Assert
            .False(
                result
                    .TimedOut);

        Assert
            .Contains(
                "no-such-branch",
                result
                    .StandardError);
    }

    // Twenty thousand paths ask more, and are answered with more, than a pipe holds: a git
    // whose answer were read only after the whole question was written would stall both.
    [Fact]
    public void An_Answer_Larger_Than_A_Pipe_Holds_Comes_Back_Whole()
    {
        File
            .WriteAllText(
                Path
                    .Combine(
                        _repository,
                        ".gitignore"),
                "*.cs\n");

        var paths
            = Enumerable
                .Range(
                    0,
                    20_000)
                .Select(
                    index => $"orchard/rows/harvest-{index:D5}.cs")
                .ToList();

        var result
            = GitProcess
                .Run(
                    string
                        .Concat(
                            paths
                                .Select(
                                    path => $"{path}\0")),
                    TimeSpan
                        .FromMinutes(
                            1),
                    _repository,
                    "check-ignore",
                    "-z",
                    "--stdin");

        Assert
            .NotNull(
                result);

        Assert
            .Equal(
                0,
                result
                    .ExitCode);

        Assert
            .Equal(
                paths,
                result
                    .StandardOutput
                    .Split(
                        '\0',
                        StringSplitOptions.RemoveEmptyEntries));
    }

    public void Dispose()
    {
        foreach (var file in Directory
            .EnumerateFiles(
                _repository,
                "*",
                SearchOption.AllDirectories))
        {
            File
                .SetAttributes(
                    file,
                    FileAttributes.Normal);
        }

        Directory
            .Delete(
                _repository,
                recursive: true);
    }
}
