using System.Diagnostics;
using Xunit;

namespace Csf.Io.Tests;

/// <summary>
/// Tests for <see cref="GitBlameProvider"/> — resolves each line of a file to the
/// e-mail local-part of the author who last committed it; an uncommitted line is
/// resolved to the current <c>git config user.email</c> handle. Design doc
/// <c>docs/todo-author-tagging.md</c>.
/// </summary>
public class GitBlameProviderTests
{
    [Fact]
    public void Blame_Maps_Committed_Lines_To_Email_Local_Part()
    {
        var repo
            = NewTempRepo();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C\n{\n}\n");

            Git(
                repo,
                "add",
                "a.cs");

            Git(
                repo,
                "commit",
                "-m",
                "init");

            var map
                = GitBlameProvider
                    .Blame(
                        file);

            Assert
                .NotNull(
                    map);

            Assert
                .Equal(
                    "jane.doe",
                    map[1]);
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
                    "csf-repo-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                dir);

        Git(
            dir,
            "init");

        // Repo-level identity so both commits and the uncommitted-line
        // current-user lookup resolve deterministically.
        Git(
            dir,
            "config",
            "user.email",
            "jane.doe@example.com");

        Git(
            dir,
            "config",
            "user.name",
            "Jane Doe");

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

    private static void DeleteRepo(
        string dir)
    {
        // .git holds read-only objects on some platforms; clear attributes first.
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
    public void Blame_Maps_Uncommitted_Line_To_Current_User()
    {
        var repo
            = NewTempRepo();

        try
        {
            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C\n{\n}\n");

            Git(
                repo,
                "add",
                "a.cs");

            Git(
                repo,
                "commit",
                "-m",
                "init");

            // Append a line that is not committed.
            File
                .WriteAllText(
                    file,
                    "class C\n{\n}\n// TODO: later\n");

            var map
                = GitBlameProvider
                    .Blame(
                        file);

            Assert
                .NotNull(
                    map);

            // The uncommitted line maps to the current git user, not null.
            Assert
                .Equal(
                    "jane.doe",
                    map[4]);

            Assert
                .Equal(
                    "jane.doe",
                    map[1]);
        }
        finally
        {
            DeleteRepo(
                repo);
        }
    }

    [Fact]
    public void Blame_Returns_Null_When_Not_A_Git_Repo()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-nogit-" + Guid.NewGuid().ToString("N"));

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
                    "class C { }");

            Assert
                .Null(
                    GitBlameProvider
                        .Blame(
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
}
