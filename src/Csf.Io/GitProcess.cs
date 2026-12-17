using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Csf.Io;

/// <summary>
/// Runs git for csf. Both output streams are read while git runs and its input is written on
/// a task of its own, so a git that writes more than a pipe holds cannot stall csf; one time
/// limit covers the whole run; git gets an input of its own, closed once
/// <c>standardInput</c> is written, so it never reads csf's; and the variables that name a
/// repository are left out of git's environment, so git finds the repository of the
/// directory it runs in. A git hook exports them (a pre-commit hook running csf passes on
/// <c>GIT_DIR</c> and <c>GIT_INDEX_FILE</c>), and with them every git csf ran would read the
/// hook's repository, whatever directory it ran in.
/// </summary>
public static class GitProcess
{
    // git help environment: the variables that name the repository, its work tree, its
    // index or its object store, and the prefix an alias runs under.
    private static readonly string[] RepositoryVariables =
    [
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
        "GIT_COMMON_DIR",
        "GIT_DIR",
        "GIT_INDEX_FILE",
        "GIT_OBJECT_DIRECTORY",
        "GIT_PREFIX",
        "GIT_WORK_TREE",
    ];

    private static readonly UTF8Encoding Utf8WithoutMark
        = new(
            encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Runs <c>git</c> with <paramref name="arguments"/> in <paramref name="workingDirectory"/>,
    /// writing <paramref name="standardInput"/> to it when given. Null when git could not be
    /// started (not on <c>PATH</c>); a git that did not finish within
    /// <paramref name="timeout"/> is ended, and its result says it timed out.
    /// </summary>
    public static GitResult? Run(
        string? standardInput,
        TimeSpan timeout,
        string? workingDirectory,
        params string[] arguments)
        => Run(
            inheritRepository: false,
            standardInput,
            timeout,
            workingDirectory,
            arguments);

    /// <summary>
    /// As <see cref="Run(string?, TimeSpan, string?, string[])"/>; with
    /// <paramref name="inheritRepository"/>, git keeps the variables that name a repository,
    /// so that a csf a hook runs asks the hook's git about the index the commit is made from
    /// (<c>git commit -a</c> and <c>git commit &lt;path&gt;</c> stage into a temporary index,
    /// named by <c>GIT_INDEX_FILE</c>).
    /// </summary>
    public static GitResult? Run(
        bool inheritRepository,
        string? standardInput,
        TimeSpan timeout,
        string? workingDirectory,
        params string[] arguments)
    {
        ProcessStartInfo processStartInfo
            = new(
                "git")
            {
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Utf8WithoutMark,
                StandardInputEncoding = Utf8WithoutMark,
                StandardOutputEncoding = Utf8WithoutMark,
                UseShellExecute = false,
                WorkingDirectory = workingDirectory,
            };

        foreach (var argument in arguments)
        {
            processStartInfo
                .ArgumentList
                .Add(
                    argument);
        }

        if (!inheritRepository)
        {
            foreach (var variable in RepositoryVariables)
            {
                processStartInfo
                    .Environment
                    .Remove(
                        variable);
            }
        }

        Process? process;

        try
        {
            process
                = Process
                    .Start(
                        processStartInfo);
        }
        catch (Win32Exception)
        {
            return null;
        }

        if (process is null)
        {
            return null;
        }

        using (process)
        {
            var standardOutput
                = process
                    .StandardOutput
                    .ReadToEndAsync();

            var standardError
                = process
                    .StandardError
                    .ReadToEndAsync();

            var written
                = WriteAndCloseAsync(
                    process,
                    standardInput
                        ?? "");

            if (!process
                .WaitForExit(
                    timeout))
            {
                try
                {
                    process
                        .Kill(
                            entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // It ended between the wait and the kill.
                }

                return GitResult.Unfinished;
            }

            // The streams end once git has exited; a child of git still holding them open
            // gets what is left of the time limit.
            if (!Task
                .WaitAll(
                    [
                        standardOutput,
                        standardError,
                        written
                    ],
                    timeout))
            {
                return GitResult.Unfinished;
            }

            return new GitResult(
                process
                    .ExitCode,
                standardError
                    .Result,
                standardOutput
                    .Result);
        }
    }

    // A git that exits before reading all of its input (a fatal error) closes the pipe:
    // that is its exit code's to report, not a failure of the write.
    private static async Task WriteAndCloseAsync(
        Process process,
        string standardInput)
    {
        try
        {
            await process
                .StandardInput
                .WriteAsync(
                    standardInput);

            process
                .StandardInput
                .Close();
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>What a git run returned; <see cref="TimedOut"/> when it did not finish in time.</summary>
public sealed record GitResult(
    int ExitCode,
    string StandardError,
    string StandardOutput,
    bool TimedOut = false)
{
    /// <summary>A run that finished with exit code 0.</summary>
    public bool Succeeded
        => !TimedOut
            && ExitCode == 0;

    internal static GitResult Unfinished { get; }
        = new(
            -1,
            "",
            "",
            TimedOut: true);
}
