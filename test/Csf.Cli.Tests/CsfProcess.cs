using System.Diagnostics;

namespace Csf.Cli.Tests;

/// <summary>
/// Runs the built csf binary as a separate process, as a user runs it, with a private runtime
/// folder for its daemon socket.
/// </summary>
internal static class CsfProcess
{
    /// <summary>
    /// Runs csf in <paramref name="folder"/>, with <paramref name="standardInput"/> on its
    /// stdin when given. A run that outlives the timeout is killed and throws, rather than
    /// hanging the test. The folder is replaced by <c>&lt;copy&gt;</c> in the output, so a
    /// path printed in full compares across copies.
    /// </summary>
    public static async Task<CsfRun> RunAsync(
        string folder,
        IReadOnlyList<string> arguments,
        string runtimeDirectory,
        IReadOnlyDictionary<string, string>? environment = null,
        IReadOnlyList<string>? command = null,
        string? standardInput = null)
    {
        var startInfo
            = StartInfo(
                folder,
                arguments,
                runtimeDirectory,
                environment,
                command);

        startInfo
            .RedirectStandardInput
            = standardInput is not null;

        using var process
            = Process
                .Start(
                    startInfo)
                ?? throw new InvalidOperationException(
                    "csf did not start");

        if (standardInput is not null)
        {
            await process
                .StandardInput
                .WriteAsync(
                    standardInput);

            process
                .StandardInput
                .Close();
        }

        var standardOutput
            = process
                .StandardOutput
                .ReadToEndAsync();

        var standardError
            = process
                .StandardError
                .ReadToEndAsync();

        using CancellationTokenSource timeout
            = new(
                TimeSpan
                    .FromMinutes(
                        2));

        try
        {
            await process
                .WaitForExitAsync(
                    timeout
                        .Token);

            await Task
                .WhenAll(
                    standardOutput,
                    standardError)
                .WaitAsync(
                    timeout
                        .Token);
        }
        catch (OperationCanceledException)
        {
            if (!process
                .HasExited)
            {
                process
                    .Kill(
                        entireProcessTree: true);
            }

            throw new TimeoutException(
                $"csf {string.Join(' ', arguments)} did not finish, or its output did not end, in {folder}");
        }

        return new CsfRun(
            process
                .ExitCode,
            (await standardError)
                .Replace(
                    folder,
                    "<copy>"),
            (await standardOutput)
                .Replace(
                    folder,
                    "<copy>"));
    }

    /// <summary>
    /// How to start csf in <paramref name="folder"/>: with its daemon socket in
    /// <paramref name="runtimeDirectory"/>, without the <c>CSF_NO_DAEMON</c> the test run
    /// sets, and with <paramref name="environment"/> added.
    /// </summary>
    /// <summary>
    /// The start info of a csf run: the csf executable, or <paramref name="command"/> (a
    /// file and the arguments before csf's own, such as <c>dotnet csf.dll</c>) when given.
    /// </summary>
    public static ProcessStartInfo StartInfo(
        string folder,
        IReadOnlyList<string> arguments,
        string runtimeDirectory,
        IReadOnlyDictionary<string, string>? environment = null,
        IReadOnlyList<string>? command = null)
    {
        var effectiveCommand
            = command
                ?? [
                    CsfBinaryPath.Resolve()
                ];

        ProcessStartInfo startInfo
            = new(
                effectiveCommand[0])
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = folder,
            };

        foreach (var argument in effectiveCommand
            .Skip(
                1)
            .Concat(
                arguments))
        {
            startInfo
                .ArgumentList
                .Add(
                    argument);
        }

        startInfo
            .Environment["XDG_RUNTIME_DIR"]
            = runtimeDirectory;

        startInfo
            .Environment
            .Remove(
                "CSF_NO_DAEMON");

        foreach (var (name, value) in environment
            ?? new Dictionary<string, string>())
        {
            startInfo
                .Environment[name]
                = value;
        }

        return startInfo;
    }
}

/// <summary>
/// What a csf process left: its exit code and both output streams.
/// </summary>
internal sealed record CsfRun(
    int ExitCode,
    string StandardError,
    string StandardOutput)
{
    public override string ToString()
        => $"exit {ExitCode}\n--- stdout\n{StandardOutput}--- stderr\n{StandardError}";
}
