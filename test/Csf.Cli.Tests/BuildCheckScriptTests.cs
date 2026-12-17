using System.Diagnostics;
using System.Runtime.Versioning;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The build-check scripts in <c>scripts/</c> judge csf on a C# repo: PASS only when csf
/// finished and the build after it has no compile error the build before it lacked. Each
/// test runs a script over a one-project repo with <c>dotnet</c> swapped for a stand-in: a
/// call to <c>csf.dll</c> runs the behaviour the test picks (crash, change nothing, break
/// the build, leave a file alone), building csf is a no-op, and every other call reaches
/// the real <c>dotnet</c>. What is under test is the script's verdict, never csf.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class BuildCheckScriptTests
    : IDisposable
{
    // Adds a file that does not compile: what a csf bug looks like to the build.
    private const string BreakTheBuild
        = """
          printf 'namespace Lib; public class Broken { public int F() => missing; }\n' > "${@: -1}/Broken.cs"
          """;

    // Leaves the tree as it is and reports success.
    private const string ChangeNothing
        = "exit 0";

    // Stops the way an unhandled .NET exception does on Linux (SIGABRT: 128 + 6).
    private const string Crash
        = """
          echo 'Unhandled exception. System.Exception: stand-in crash' >&2
          exit 134
          """;

    // Leaves one file alone the way csf does: an error line for it, then exit 2.
    private const string LeaveAFileAlone
        = """
          echo "error: ${@: -1}/A.cs: stand-in error"
          exit 2
          """;

    // A call to csf.dll runs the test's behaviour; building csf is a no-op (the scripts
    // build it when csf.dll is missing, and corpus-build-check.sh always does); anything
    // else goes to the real dotnet, found on PATH once this directory is off it.
    private const string StandInDotnet
        = """
          #!/usr/bin/env bash
          case "${1:-}" in
            *csf.dll) shift; exec bash "$CSF_STAND_IN" "$@" ;;
          esac
          if [[ "${1:-}" == build && "${2:-}" == */src/Csf.Cli/Csf.Cli.csproj ]]; then
            exit 0
          fi
          export PATH="${PATH#"$(cd "$(dirname "$0")" && pwd)":}"
          exec dotnet "$@"
          """;

    private static readonly string TargetFramework
        = $"net{Environment.Version.Major}.0";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-build-check-")
            .FullName;

    [LinuxFact]
    public async Task A_Build_That_Stops_Before_The_Compiler_Cannot_Pass_The_Corpus_Check()
    {
        var corpus
            = OneProjectRepo(
                "corpus",
                stopBeforeCompiling: true);

        var result
            = await RunAsync(
                csfBehaviour: ChangeNothing,
                environment: new Dictionary<string, string>
                {
                    ["CSF_CORPUS_ROOT"] = corpus
                },
                script: "corpus-build-check.sh");

        Assert
            .Equal(
                2,
                result
                    .ExitCode);

        Assert
            .Contains(
                "CANNOT JUDGE",
                result
                    .Error);

        Assert
            .DoesNotContain(
                "PASS",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task A_Build_That_Stops_Before_The_Compiler_Cannot_Pass_The_Repo_Check()
    {
        var repo
            = OneProjectRepo(
                "repo",
                stopBeforeCompiling: true);

        var result
            = await RunAsync(
                argument: repo,
                csfBehaviour: ChangeNothing,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                2,
                result
                    .ExitCode);

        Assert
            .Contains(
                "CANNOT JUDGE [repo]",
                result
                    .Error);

        Assert
            .DoesNotContain(
                "PASS",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task A_Csf_Crash_Fails_The_Batch()
    {
        var remotes
            = Path
                .Combine(
                    _root,
                    "remotes");

        var remote
            = OneProjectRepo(
                Path
                    .Combine(
                        "remotes",
                        "owner",
                        "lib.git"));

        GitIgnoredWalkTests
            .Git(
                remote,
                "init",
                "-q");

        GitIgnoredWalkTests
            .Git(
                remote,
                "add",
                "-A");

        GitIgnoredWalkTests
            .Git(
                remote,
                "-c",
                "user.name=Test",
                "-c",
                "user.email=jane.doe@example.com",
                "-c",
                "commit.gpgsign=false",
                "commit",
                "-q",
                "-m",
                "lib");

        var result
            = await RunAsync(
                csfBehaviour: Crash,
                environment: new Dictionary<string, string>
                {
                    ["GIT_CONFIG_COUNT"] = "1",
                    ["GIT_CONFIG_KEY_0"] = $"url.file://{remotes}/.insteadOf",
                    ["GIT_CONFIG_VALUE_0"] = "https://github.com/",
                },
                list: "owner/lib",
                script: "run-batch.sh");

        Assert
            .Equal(
                1,
                result
                    .ExitCode);

        Assert
            .Contains(
                "SUMMARY: 0/1 PASSED.",
                result
                    .Output);

        Assert
            .Contains(
                "  - owner/lib",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task A_Csf_Crash_Fails_The_Corpus_Check()
    {
        var corpus
            = OneProjectRepo(
                "corpus");

        var result
            = await RunAsync(
                csfBehaviour: Crash,
                environment: new Dictionary<string, string>
                {
                    ["CSF_CORPUS_ROOT"] = corpus
                },
                script: "corpus-build-check.sh");

        Assert
            .Equal(
                1,
                result
                    .ExitCode);

        Assert
            .Contains(
                "FAIL: csf exited 134",
                result
                    .Error);

        Assert
            .DoesNotContain(
                "PASS",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task A_Csf_Crash_Fails_The_Repo_Check()
    {
        var repo
            = OneProjectRepo(
                "repo");

        var result
            = await RunAsync(
                argument: repo,
                csfBehaviour: Crash,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                1,
                result
                    .ExitCode);

        Assert
            .Contains(
                "FAIL [repo]: csf exited 134",
                result
                    .Error);

        Assert
            .DoesNotContain(
                "PASS",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task A_Csf_That_Breaks_The_Build_Fails_The_Repo_Check()
    {
        var repo
            = OneProjectRepo(
                "repo");

        var result
            = await RunAsync(
                argument: repo,
                csfBehaviour: BreakTheBuild,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                1,
                result
                    .ExitCode);

        Assert
            .Contains(
                "csf introduced 1 new compile error(s)",
                result
                    .Error);

        Assert
            .Contains(
                "error CS0103",
                result
                    .Error);
    }

    [LinuxFact]
    public async Task A_Csf_That_Changes_Nothing_Passes_The_Repo_Check()
    {
        var repo
            = OneProjectRepo(
                "repo");

        var result
            = await RunAsync(
                argument: repo,
                csfBehaviour: ChangeNothing,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                0,
                result
                    .ExitCode);

        Assert
            .Contains(
                "PASS [repo]: csf added 0 net-new errors",
                result
                    .Output);

        Assert
            .Contains(
                "projects built: 1",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task A_Repo_With_Two_Solution_Files_Cannot_Pass_The_Repo_Check()
    {
        var repo
            = OneProjectRepo(
                Path
                    .Combine(
                        "repo",
                        "Lib"));

        var root
            = Path
                .GetDirectoryName(
                    repo)!;

        foreach (var name in new[]
            {
                "one.slnx",
                "two.slnx",
            })
        {
            File
                .WriteAllText(
                    Path
                        .Combine(
                            root,
                            name),
                    """<Solution><Project Path="Lib/Lib.csproj" /></Solution>""");
        }

        var result
            = await RunAsync(
                argument: root,
                csfBehaviour: ChangeNothing,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                2,
                result
                    .ExitCode);

        Assert
            .Contains(
                "CANNOT JUDGE [repo]",
                result
                    .Error);

        // The build's own words, which every SDK uses: the code differs (MSB1011 up to
        // .NET 9, MSB1050 since).
        Assert
            .Contains(
                "more than one project or solution file",
                result
                    .Error);
    }

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    [LinuxFact]
    public async Task Files_Csf_Leaves_Alone_Are_Named_When_The_Repo_Check_Passes()
    {
        var repo
            = OneProjectRepo(
                "repo");

        var result
            = await RunAsync(
                argument: repo,
                csfBehaviour: LeaveAFileAlone,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                0,
                result
                    .ExitCode);

        Assert
            .Contains(
                $"error: {repo}/A.cs: stand-in error",
                result
                    .Output);

        Assert
            .Contains(
                "csf exit 2",
                result
                    .Output);
    }

    [LinuxFact]
    public async Task The_Repo_Check_Leaves_No_Temporary_Files()
    {
        var repo
            = OneProjectRepo(
                "repo");

        var result
            = await RunAsync(
                argument: repo,
                csfBehaviour: ChangeNothing,
                script: "repo-build-check.sh");

        Assert
            .Equal(
                0,
                result
                    .ExitCode);

        // mktemp names its files and directories tmp.XXXXXXXXXX; the builds' own
        // scratch (MSBuild's and NuGet's) is not the script's to remove.
        Assert
            .Empty(
                Directory
                    .EnumerateFileSystemEntries(
                        Path
                            .Combine(
                                _root,
                                "tmp"),
                        "tmp.*"));
    }

    // A repo with one project and one source file; stopBeforeCompiling adds a target
    // that fails the build before the compiler runs.
    private string OneProjectRepo(
        string relativePath,
        bool stopBeforeCompiling = false)
    {
        var directory
            = Path
                .Combine(
                    _root,
                    relativePath);

        Directory
            .CreateDirectory(
                directory);

        var stop
            = stopBeforeCompiling
                ? """<Target Name="StopBeforeTheCompiler" BeforeTargets="CoreCompile"><Error Text="this build stops before the compiler runs" /></Target>"""
                : "";

        File
            .WriteAllText(
                Path
                    .Combine(
                        directory,
                        "Lib.csproj"),
                $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>{TargetFramework}</TargetFramework></PropertyGroup>{stop}</Project>""");

        File
            .WriteAllText(
                Path
                    .Combine(
                        directory,
                        "A.cs"),
                "namespace Lib; public class A { public int F() => 1; }\n");

        return directory;
    }

    // Runs a script from a copy of scripts/ whose csf.dll is a placeholder, with the
    // stand-in dotnet first on PATH and csfBehaviour as what a csf.dll call does.
    private async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string csfBehaviour,
        string script,
        string? argument = null,
        IReadOnlyDictionary<string, string>? environment = null,
        string? list = null)
    {
        var csfRoot
            = Path
                .Combine(
                    _root,
                    "csf");

        var scripts
            = Path
                .Combine(
                    csfRoot,
                    "scripts");

        Directory
            .CreateDirectory(
                scripts);

        foreach (var name in new[]
            {
                "corpus-build-check.sh",
                "repo-build-check.sh",
                "run-batch.sh",
            })
        {
            File
                .Copy(
                    Path
                        .Combine(
                            ScriptsDirectory(),
                            name),
                    Path
                        .Combine(
                            scripts,
                            name),
                    overwrite: true);
        }

        File
            .WriteAllText(
                Path
                    .Combine(
                        scripts,
                        "external-repos.list"),
                $"{list}\n");

        var csfDll
            = Path
                .Combine(
                    csfRoot,
                    "src",
                    "Csf.Cli",
                    "bin",
                    "Release",
                    "net11.0",
                    "csf.dll");

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        csfDll)!);

        File
            .WriteAllText(
                csfDll,
                "");

        var bin
            = Path
                .Combine(
                    _root,
                    "bin");

        Directory
            .CreateDirectory(
                bin);

        var dotnet
            = Path
                .Combine(
                    bin,
                    "dotnet");

        File
            .WriteAllText(
                dotnet,
                $"{StandInDotnet}\n");

        File
            .SetUnixFileMode(
                dotnet,
                UnixFileMode.UserRead
                    | UnixFileMode.UserWrite
                    | UnixFileMode.UserExecute);

        var standIn
            = Path
                .Combine(
                    _root,
                    "csf-stand-in.sh");

        File
            .WriteAllText(
                standIn,
                $"{csfBehaviour}\n");

        var temporary
            = Path
                .Combine(
                    _root,
                    "tmp");

        Directory
            .CreateDirectory(
                temporary);

        ProcessStartInfo startInfo
            = new(
                "bash")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                WorkingDirectory = _root,
            };

        startInfo
            .ArgumentList
            .Add(
                Path
                    .Combine(
                        scripts,
                        script));

        if (argument is not null)
        {
            startInfo
                .ArgumentList
                .Add(
                    argument);
        }

        startInfo
            .Environment["CSF_STAND_IN"]
            = standIn;

        startInfo
            .Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]
            = "1";

        startInfo
            .Environment["DOTNET_NOLOGO"]
            = "1";

        startInfo
            .Environment["MSBUILDDISABLENODEREUSE"]
            = "1";

        startInfo
            .Environment["PATH"]
            = $"{bin}:{Environment.GetEnvironmentVariable("PATH")}";

        startInfo
            .Environment["TMPDIR"]
            = temporary;

        // No compiler server outlives the test.
        startInfo
            .Environment["UseSharedCompilation"]
            = "false";

        foreach (var (key, value) in environment
            ?? new Dictionary<string, string>())
        {
            startInfo
                .Environment[key]
                = value;
        }

        using var process
            = Process
                .Start(
                    startInfo)!;

        var output
            = process
                .StandardOutput
                .ReadToEndAsync();

        var error
            = process
                .StandardError
                .ReadToEndAsync();

        using CancellationTokenSource timeout
            = new(
                TimeSpan
                    .FromMinutes(
                        5));

        try
        {
            await process
                .WaitForExitAsync(
                    timeout
                        .Token);
        }
        catch (OperationCanceledException)
        {
            process
                .Kill(
                    entireProcessTree: true);

            throw;
        }

        return (
            process
                .ExitCode,
            await output,
            await error);
    }

    private static string ScriptsDirectory()
    {
        for (
            DirectoryInfo? directory
                = new(
                    AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            var scripts
                = Path
                    .Combine(
                        directory
                            .FullName,
                        "scripts");

            if (File
                .Exists(
                    Path
                        .Combine(
                            scripts,
                            "repo-build-check.sh")))
            {
                return scripts;
            }
        }

        throw new InvalidOperationException(
            $"no scripts/repo-build-check.sh above {AppContext.BaseDirectory}");
    }
}

/// <summary>A fact that runs on Linux, where the scripts run, and is skipped elsewhere.</summary>
sealed file class LinuxFactAttribute
    : FactAttribute
{
    public LinuxFactAttribute()
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip
                = "the build-check scripts run on Linux";
        }
    }
}
