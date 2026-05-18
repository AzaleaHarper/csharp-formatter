using System;
using System.Diagnostics;
using System.IO;
using Csf.Io;
using Xunit;

namespace Csf.Io.Tests;

/// <summary>
/// Tests for <see cref="GitBlameProvider"/> — resolves each line of a file to the
/// e-mail local-part of the author who last committed it. Design doc
/// <c>docs/todo-author-tagging.md</c>.
/// </summary>
public class GitBlameProviderTests
{
    [Fact]
    public void Blame_Maps_Committed_Lines_To_Email_Local_Part()
    {
        var repo = NewTempRepo();

        try
        {
            var file = Path.Combine(
                repo,
                "a.cs");

            File.WriteAllText(
                file,
                "class C\n{\n}\n");

            Git(
                repo,
                "add",
                "a.cs");

            CommitAll(
                repo);

            var map = GitBlameProvider.Blame(
                file);

            Assert.NotNull(
                map);

            Assert.Equal(
                "jane.doe",
                map![1]);
        }
        finally
        {
            DeleteRepo(
                repo);
        }
    }

    private static string NewTempRepo()
    {
        var dir = Path.Combine(
            Path.GetTempPath(),
            "csf-repo-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(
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
        var processStartInfo = new ProcessStartInfo(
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

        using var process = Process.Start(
            processStartInfo)!;

        process
            .WaitForExit();

        Assert.Equal(
            0,
            process
                .ExitCode);
    }

    private static void CommitAll(
        string repo)
        => Git(repo, "-c", "user.name=Test", "-c", "user.email=jane.doe@example.com", "commit", "-m", "init");

    private static void DeleteRepo(
        string dir)
    {
        // .git holds read-only objects on some platforms; clear attributes first.
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(
                file,
                FileAttributes.Normal);
        }

        Directory.Delete(
            dir,
            recursive: true);
    }

    [Fact]
    public void Blame_Maps_Uncommitted_Line_To_Null_Handle()
    {
        var repo = NewTempRepo();

        try
        {
            var file = Path.Combine(
                repo,
                "a.cs");

            File.WriteAllText(
                file,
                "class C\n{\n}\n");

            Git(
                repo,
                "add",
                "a.cs");

            CommitAll(
                repo);

            // Append a line that is not committed.
            File.WriteAllText(
                file,
                "class C\n{\n}\n// TODO: later\n");

            var map = GitBlameProvider.Blame(
                file);

            Assert.NotNull(
                map);

            Assert.Null(
                map![4]);

            Assert.Equal(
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
        var dir = Path.Combine(
            Path.GetTempPath(),
            "csf-nogit-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(
            dir);

        try
        {
            var file = Path.Combine(
                dir,
                "a.cs");

            File.WriteAllText(
                file,
                "class C { }");

            Assert.Null(
                GitBlameProvider.Blame(
                    file));
        }
        finally
        {
            Directory.Delete(
                dir,
                recursive: true);
        }
    }
}
