using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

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
    /// path printed in full compares across copies; what Windows writes its own way is shown
    /// as on Unix (<see cref="RunBytesAsync"/> has the bytes).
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

        startInfo.RedirectStandardInput
            = standardInput is not null;

        using var process
            = Process.Start(startInfo)
            ?? throw new InvalidOperationException("csf did not start");

        if (standardInput is not null)
        {
            await process
                .StandardInput
                .WriteAsync(standardInput);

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

        await WaitForExitAsync(
            arguments,
            folder,
            process,
            standardOutput,
            standardError);

        return new CsfRun(
            process.ExitCode,
            Shown(
                folder,
                await standardError),
            Shown(
                folder,
                await standardOutput));
    }

    // The folder as <copy>. On Windows also LF line ends, and forward slashes in the lines that
    // name a file (`formatted: src\A.cs`) or show the folder, so one expectation holds on every
    // system. Any other line keeps its backslashes: a diff's, source text, a command to type.
    private static string Shown(
        string folder,
        string output)
    {
        var shown
            = output.Replace(
                folder,
                "<copy>");

        return OperatingSystem.IsWindows()
            ? Regex.Replace(
                shown.ReplaceLineEndings("\n"),
                @"^(?:(?:error|warning|formatted|would format|would rewrite caller|rewrote caller): |.*<copy>).*$",
                line => line
                    .Value
                    .Replace(
                        '\\',
                        '/'),
                RegexOptions.Multiline)
            : shown;
    }

    /// <summary>
    /// As <see cref="RunAsync"/>, in bytes: <paramref name="standardInput"/> goes to csf's
    /// stdin as it is and stdout comes back undecoded, so a test sees the encoding csf chose.
    /// </summary>
    public static async Task<CsfByteRun> RunBytesAsync(
        string folder,
        IReadOnlyList<string> arguments,
        string runtimeDirectory,
        byte[] standardInput,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo
            = StartInfo(
                folder,
                arguments,
                runtimeDirectory,
                environment);

        startInfo.RedirectStandardInput
            = true;

        using var process
            = Process.Start(startInfo)
            ?? throw new InvalidOperationException("csf did not start");

        await process
            .StandardInput
            .BaseStream
            .WriteAsync(standardInput);

        process
            .StandardInput
            .Close();

        using MemoryStream standardOutput = new();

        var standardOutputRead
            = process
                .StandardOutput
                .BaseStream
                .CopyToAsync(standardOutput);

        var standardError
            = process
                .StandardError
                .ReadToEndAsync();

        await WaitForExitAsync(
            arguments,
            folder,
            process,
            standardOutputRead,
            standardError);

        return new CsfByteRun(
            process.ExitCode,
            await standardError,
            standardOutput.ToArray());
    }

    // A run that outlives the timeout is killed and throws, rather than hanging the test.
    private static async Task WaitForExitAsync(
        IReadOnlyList<string> arguments,
        string folder,
        Process process,
        params Task[] output)
    {
        using CancellationTokenSource timeout
            = new(
                TimeSpan.FromMinutes(2));

        try
        {
            await process.WaitForExitAsync(timeout.Token);

            await Task.WhenAll(output)
                .WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            throw new TimeoutException(
                $"csf {string.Join(' ', arguments)} did not finish, or its output did not end, in {folder}");
        }
    }

    /// <summary>
    /// How to start csf in <paramref name="folder"/>: the csf executable, or
    /// <paramref name="command"/> (a file and the arguments before csf's own, such as
    /// <c>dotnet csf.dll</c>) when given, with its daemon socket in
    /// <paramref name="runtimeDirectory"/>, without the <c>CSF_NO_DAEMON</c> the test run sets, and
    /// with <paramref name="environment"/> added.
    /// </summary>
    public static ProcessStartInfo StartInfo(
        string folder,
        IReadOnlyList<string> arguments,
        string runtimeDirectory,
        IReadOnlyDictionary<string, string>? environment = null,
        IReadOnlyList<string>? command = null)
    {
        var effectiveCommand
            = command ??
            [
                CsfBinaryPath.Resolve(),
            ];

        ProcessStartInfo startInfo
            = new(effectiveCommand[0])
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = folder,
            };

        foreach (var argument in effectiveCommand
            .Skip(1)
            .Concat(arguments))
        {
            startInfo
                .ArgumentList
                .Add(argument);
        }

        startInfo.Environment["XDG_RUNTIME_DIR"]
            = runtimeDirectory;

        startInfo
            .Environment
            .Remove("CSF_NO_DAEMON");

        foreach (var (name, value) in environment
            ?? new Dictionary<string, string>())
        {
            startInfo.Environment[name]
                = value;
        }

        return startInfo;
    }

    /// <summary>
    /// The three numbers of the version the csf binary reports: 0, 3 and 0 for
    /// <c>csf 0.3.0-dev+abc1234</c>.
    /// </summary>
    public static async Task<(int Major, int Minor, int Patch)> VersionAsync(
        string folder,
        string runtimeDirectory)
    {
        var run
            = await RunAsync(
                folder,
                [
                    "--version",
                ],
                runtimeDirectory);

        var numbers
            = run
                .StandardOutput
                .Trim()
                .Split(' ')[^1]
                .Split(
                    '.',
                    '-',
                    '+');

        return (int.Parse(
                    numbers[0],
                    CultureInfo.InvariantCulture),
                int.Parse(
                    numbers[1],
                    CultureInfo.InvariantCulture),
                int.Parse(
                    numbers[2],
                    CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// What a csf process left, its stdout as the bytes it wrote.
/// </summary>
internal sealed record CsfByteRun(
    int ExitCode,
    string StandardError,
    byte[] StandardOutput)
{
    public override string ToString()
        => $"exit {ExitCode}\n--- stdout, in hex\n{Convert.ToHexString(StandardOutput)}\n--- stderr\n{StandardError}";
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
