using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>
/// Detects a stale or missing <c>project.assets.json</c> and, when asked, regenerates it
/// by shelling out to <c>dotnet restore</c>. Running <c>dotnet</c> as a subprocess is
/// AOT-safe — unlike <c>MSBuildWorkspace</c>, it does not load MSBuild via reflection
/// into this process.
/// </summary>
public static partial class RestoreInvoker
{
    private static readonly string[] BuildPropFileNames =
    [
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
    ];

    /// <summary>The conventional assets-file location for a project.</summary>
    public static string AssetsPathFor(
        string projectPath)
        => Path
            .Combine(
                Path
                    .GetDirectoryName(
                        Path
                            .GetFullPath(
                                projectPath))!,
                "obj",
                "project.assets.json");

    /// <summary>
    /// The first <c>error XX0000:</c> line of a failed restore's output (NuGet's
    /// <c>error NU1101: …</c>, MSBuild's <c>error MSB4025: …</c>) without the project path
    /// NuGet writes before it (<c>path : error</c>) or MSBuild does (<c>path(2,3): error</c>)
    /// and the <c>[path]</c> after it; the last non-empty line when no line is an error.
    /// </summary>
    internal static string? FirstErrorLine(
        string standardError,
        string standardOutput)
    {
        string? lastLine
            = null;

        foreach (var line in Lines(
                standardOutput)
                .Concat(
                    Lines(
                        standardError)))
        {
            var match
                = ErrorLine()
                    .Match(
                        line);

            if (match.Success)
            {
                return match
                    .Groups["error"]
                    .Value
                    .Trim();
            }

            lastLine
                = line;
        }

        return lastLine;
    }

    private static IEnumerable<string> Lines(
        string text)
        => text
            .Split(
                '\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0);

    [GeneratedRegex(@"^(?:.*?: )?(?<error>error [A-Z]+\d+:.*?)(?: \[[^\]]*\])?$")]
    private static partial Regex ErrorLine();

    /// <summary>
    /// True when <paramref name="projectPath"/>'s <c>obj/project.assets.json</c> is
    /// missing, or older than the project file or any governing build-prop file.
    /// </summary>
    public static bool IsAssetsStale(
        string projectPath)
    {
        var fullProjectPath
            = Path
                .GetFullPath(
                    projectPath);

        var assetsTime
            = CachedLastWriteTimeUtc(
                AssetsPathFor(
                    fullProjectPath));

        if (assetsTime is null)
        {
            return true;
        }

        foreach (string inputFile in InputFiles(fullProjectPath))
        {
            var inputTime
                = CachedLastWriteTimeUtc(
                    inputFile);

            if (inputTime is { } time
                && time > assetsTime)
            {
                return true;
            }
        }

        return false;
    }

    // A file's last-write time, or null when it does not exist. Build-prop ancestors are
    // shared across many projects, so the run keeps each answer (RunScope): without that
    // every project would re-stat every ancestor (N projects * ~4 ancestors * 3 prop files).
    // Only for the run: the next run a daemon serves must see a project edited since.
    private static DateTime? CachedLastWriteTimeUtc(
        string filePath)
        => RunScope.Active is { } runScope
            ? runScope
                .LastWriteTimes
                .GetOrAdd(
                    filePath,
                    LastWriteTimeUtcOrNull)
            : LastWriteTimeUtcOrNull(
                filePath);

    private static DateTime? LastWriteTimeUtcOrNull(
        string path)
        => File
            .Exists(
                path)
            ? File
                .GetLastWriteTimeUtc(
                    path)
            : null;

    private static IEnumerable<string> InputFiles(
        string fullProjectPath)
    {
        yield return fullProjectPath;

        var projectDirectory
            = Path
                .GetDirectoryName(
                    fullProjectPath);

        if (projectDirectory is null)
        {
            yield break;
        }

        foreach (var directory in DirectoryWalk
                .Ancestors(
                    projectDirectory))
        {
            foreach (string buildPropFileName in BuildPropFileNames)
            {
                yield return Path.Combine(directory, buildPropFileName);
            }
        }
    }

    /// <summary>
    /// <see cref="IsAssetsStale"/> with the assets file's time read afresh: for a project the
    /// run may just have restored, whose missing assets file the run's cache saw before.
    /// </summary>
    public static bool IsAssetsStaleNow(
        string projectPath)
    {
        RunScope.Active
            ?.LastWriteTimes
            .TryRemove(
                AssetsPathFor(
                    Path
                        .GetFullPath(
                            projectPath)),
                out _);

        return IsAssetsStale(
            projectPath);
    }

    /// <summary>
    /// Runs <c>dotnet restore</c> on <paramref name="targetPath"/> (a <c>.sln</c> or
    /// <c>.csproj</c>) and says how it ended: the exit code and, when it failed, the first
    /// error line it printed (<see cref="FirstErrorLine"/>) or why the process could not
    /// start. Before this the answer was a bare <c>bool</c>, and a failed restore left no
    /// word anywhere while changing the output (audit RST, 2026-12-13).
    /// </summary>
    public static RestoreResult Restore(
        string targetPath)
    {
        ProcessStartInfo processStartInfo
            = new(
                DotnetInstallation.Executable)
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        WithoutReusedNodes(
            processStartInfo);

        processStartInfo
            .ArgumentList
            .Add(
                "restore");

        processStartInfo
            .ArgumentList
            .Add(
                targetPath);

        try
        {
            using var process
                = Process
                    .Start(
                        processStartInfo);

            if (process is null)
            {
                return new RestoreResult(
                    -1,
                    "dotnet could not be started");
            }

            // Drain both streams concurrently before WaitForExit to prevent
            // a deadlock when dotnet restore fills the OS pipe buffer.
            var standardErrorTask
                = process
                    .StandardError
                    .ReadToEndAsync();

            var standardOutputTask
                = process
                    .StandardOutput
                    .ReadToEndAsync();

            process
                .WaitForExit();

            var standardError
                = standardErrorTask
                    .Result;

            var standardOutput
                = standardOutputTask
                    .Result;

            return new RestoreResult(
                process.ExitCode,
                process.ExitCode == 0
                    ? null
                    : FirstErrorLine(
                        standardError,
                        standardOutput));
        }
        catch (Exception exception)
        when (exception is System.ComponentModel.Win32Exception
            or InvalidOperationException)
        {
            // `dotnet` is not on PATH, or the process could not be started.
            return new RestoreResult(
                -1,
                $"dotnet could not be started: {exception.Message}");
        }
    }

    /// <summary>
    /// Keeps a child <c>dotnet</c> from leaving MSBuild nodes behind. csf reads the child's
    /// redirected output to the end; a worker node kept alive for reuse inherits that output
    /// and holds it open, so the read waits until the node times out. Restoring a solution
    /// under <c>MSBUILDENSURESTDOUTFORTASKPROCESSES=1</c> (which <c>dotnet test</c> gives the
    /// test host, where csf's end-to-end tests run it) left such a node and held csf for
    /// minutes; with node reuse off the same restore took 2 seconds.
    /// </summary>
    internal static void WithoutReusedNodes(
        ProcessStartInfo processStartInfo)
        => processStartInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
}

/// <summary>How a <c>dotnet restore</c> run ended.</summary>
/// <param name="ExitCode">The process's exit code; -1 when it could not be started.</param>
/// <param name="FirstError">
/// The first error line of a failed run, or why the process could not start; null when the
/// restore succeeded.
/// </param>
public sealed record RestoreResult(
    int ExitCode,
    string? FirstError)
{
    /// <summary>True when the restore exited 0.</summary>
    public bool Succeeded
        => ExitCode == 0;
}
