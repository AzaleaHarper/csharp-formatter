using System.Diagnostics;

namespace Csf.Cli.Tests;

/// <summary>
/// A git repository in a temp folder for the tests of <c>--staged</c> and <c>--since</c>:
/// files are written, staged and committed through the real git, as a user's would be.
/// </summary>
internal sealed class TempGitRepository
    : IDisposable
{
    // Given per command, so that the commits have an identity and meet no hook or signing
    // of the machine's, and no config is written.
    private static readonly string[] Configuration
        =
        [
            "-c",
            "user.name=csf tests",
            "-c",
            "user.email=csf-tests@example.invalid",
            "-c",
            "commit.gpgsign=false",
            "-c",
            "core.hooksPath=/dev/null",
        ];

    public TempGitRepository()
    {
        Root
            = Directory.CreateTempSubdirectory("csf-git-")
                .FullName;

        Git(
            "init",
            "-q",
            "-b",
            "main");
    }

    public string Root { get; }

    public void Commit(
        string message)
        => Git(
            "commit",
            "-q",
            "--allow-empty",
            "-m",
            message);

    /// <summary>Deletes a folder that holds git repositories.</summary>
    internal static void DeleteFolder(
        string folder)
    {
        // git writes its objects read-only, and Windows does not delete a read-only file.
        foreach (var path in Directory.EnumerateFiles(
            folder,
            "*",
            SearchOption.AllDirectories))
        {
            File.SetAttributes(
                path,
                FileAttributes.Normal);
        }

        Directory.Delete(
            folder,
            recursive: true);
    }

    public void Dispose()
        => DeleteFolder(Root);

    /// <summary>Runs git in the repository and returns its stdout; a failure throws.</summary>
    public string Git(
        params string[] arguments)
        => Git(
            environment: null,
            arguments);

    /// <summary>
    /// As <see cref="Git(string[])"/>, with <paramref name="environment"/> added to git's.
    /// </summary>
    public string Git(
        IReadOnlyDictionary<string, string>? environment,
        params string[] arguments)
    {
        ProcessStartInfo startInfo
            = new("git")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = Root,
            };

        foreach (var (name, value) in environment
            ?? new Dictionary<string, string>())
        {
            startInfo.Environment[name]
                = value;
        }

        foreach (var argument in Configuration.Concat(arguments))
        {
            startInfo
                .ArgumentList
                .Add(argument);
        }

        using var process
            = Process.Start(startInfo)
            ?? throw new InvalidOperationException("git did not start");

        var standardOutput
            = process
                .StandardOutput
                .ReadToEnd();

        var standardError
            = process
                .StandardError
                .ReadToEnd();

        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"git {string.Join(' ', arguments)} exited {process.ExitCode}: {standardError}");
        }

        return standardOutput;
    }

    public string Path(
        string relative)
        => System.IO.Path.GetFullPath(
            relative,
            Root);

    public void Stage(
        string relative)
        => Git(
            "add",
            "--",
            relative);

    /// <summary>Writes <paramref name="relative"/> with <paramref name="text"/>, folders made.</summary>
    public string Write(
        string relative,
        string text)
    {
        var path
            = Path(relative);

        Directory.CreateDirectory(
            System.IO.Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            text);

        return path;
    }
}
