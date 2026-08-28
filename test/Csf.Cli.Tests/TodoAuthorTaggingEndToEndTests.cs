using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// End-to-end tests for TODO author tagging through <see cref="FormatRunner"/> —
/// a marker on a committed line gains the blame author's handle, tagging is
/// idempotent, and formatting outside a git repo leaves the marker untagged
/// without erroring. Design doc
/// <c>docs/todo-author-tagging.md</c>.
/// </summary>
public class TodoAuthorTaggingEndToEndTests
{
    [Fact]
    public async Task Format_Outside_A_Git_Repo_Leaves_The_Marker_Untagged()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-nogit-e2e-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                dir);

        try
        {
            var file
                = Path
                    .Combine(
                        dir,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C\n{\n    // TODO: fix it\n}\n");

            var formatResult
                = await new FormatRunner()
                    .FormatAsync(
                        checkOnly: false,
                        path: file,
                        useWorkspace: false);

            Assert
                .NotEqual(
                    FormatStatus.Errored,
                    formatResult.Status);

            Assert
                .Contains(
                    "// TODO: fix it",
                    File
                        .ReadAllText(
                            file));

            Assert
                .DoesNotContain(
                    "(@",
                    File
                        .ReadAllText(
                            file));
        }
        finally
        {
            Directory
                .Delete(
                    dir,
                    recursive: true);
        }
    }

    [Fact]
    public async Task Format_Tags_A_Committed_Todo_With_The_Blame_Author()
    {
        var repo
            = NewTempRepo();

        try
        {
            var file
                = CommitFile(
                    "class C\n{\n    // TODO: fix it\n}\n",
                    repo);

            await new FormatRunner()
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

            Assert
                .Contains(
                    "// TODO(@jane.doe): fix it",
                    File
                        .ReadAllText(
                            file));
        }
        finally
        {
            DeleteRepo(
                repo);
        }
    }

    private static string NewTempRepo()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-e2e-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                dir);

        Git(
            dir,
            "init");

        return dir;
    }

    private static void Git(
        string workingDir,
        params string[] args)
    {
        ProcessStartInfo processStartInfo
            = new(
                "git")
            {
                WorkingDirectory = workingDir
            };

        foreach (var arg in args)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    arg);
        }

        using var process
            = Process
                .Start(
                    processStartInfo)!;

        process
            .WaitForExit();

        Assert
            .Equal(
                0,
                process.ExitCode);
    }

    private static string CommitFile(
        string content,
        string repo)
    {
        var file
            = Path
                .Combine(
                    repo,
                    "a.cs");

        File
            .WriteAllText(
                file,
                content);

        Git(
            repo,
            "add",
            "a.cs");

        Git(
            repo,
            "-c",
            "user.name=Test",
            "-c",
            "user.email=jane.doe@example.com",
            "commit",
            "-m",
            "init");

        return file;
    }

    private static void DeleteRepo(
        string dir)
    {
        foreach (var file in Directory
                .EnumerateFiles(
                    dir,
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
                dir,
                recursive: true);
    }

    [Fact]
    public async Task Tagging_Is_Idempotent()
    {
        var repo
            = NewTempRepo();

        try
        {
            var file
                = CommitFile(
                    "class C\n{\n    // TODO: fix it\n}\n",
                    repo);

            await new FormatRunner()
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

            var first
                = File
                    .ReadAllText(
                        file);

            await new FormatRunner()
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

            var second
                = File
                    .ReadAllText(
                        file);

            Assert
                .Equal(
                    first,
                    second);

            Assert
                .Single(
                    Regex
                        .Matches(
                            second,
                            @"\(@jane\.doe\)"));
        }
        finally
        {
            DeleteRepo(
                repo);
        }
    }
}
