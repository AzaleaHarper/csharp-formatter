using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>
/// Detects a stale or missing <c>project.assets.json</c> and, when asked, regenerates it
/// with <c>dotnet restore</c> as a subprocess, which, unlike <c>MSBuildWorkspace</c>, loads
/// no MSBuild by reflection and so works under NativeAOT.
/// </summary>
public static partial class RestoreInvoker
{
    private static readonly string[] BuildPropFileNames
        =
        [
            "Directory.Build.props",
            "Directory.Build.targets",
            "Directory.Packages.props",
        ];

    public static string AssetsPathFor(
        string projectPath)
        => Path.Combine(
            Path.GetDirectoryName(
                Path.GetFullPath(projectPath))!,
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

        foreach (var line in Lines(standardOutput)
            .Concat(
                Lines(standardError)))
        {
            var match
                = ErrorLine()
                    .Match(line);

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
            .Split('\n')
            .Select(line => line.Trim())
            .Where(
                line => line.Length > 0);

    [GeneratedRegex(
        @"^(?:.*?: )?(?<error>error [A-Z]+\d+:.*?)(?: \[[^\]]*\])?$")]
    private static partial Regex ErrorLine();

    /// <summary>
    /// Whether the assets file is missing or older than the project file or any governing
    /// build-prop file.
    /// </summary>
    public static bool IsAssetsStale(
        string projectPath)
    {
        var fullProjectPath
            = Path.GetFullPath(projectPath);

        var assetsTime
            = CachedLastWriteTimeUtc(
                AssetsPathFor(fullProjectPath));

        if (assetsTime is null)
        {
            return true;
        }

        foreach (string inputFile in InputFiles(fullProjectPath))
        {
            var inputTime
                = CachedLastWriteTimeUtc(inputFile);

            if (inputTime is { } time
                && time > assetsTime)
            {
                return true;
            }
        }

        return false;
    }

    // Build-prop ancestors are shared by many projects, so the run keeps each answer rather
    // than stat every ancestor per project; only for the run, because the next run a daemon
    // serves must see a project edited since.
    private static DateTime? CachedLastWriteTimeUtc(
        string filePath)
        => RunScope.Active is { } runScope
        ? runScope
            .LastWriteTimes
            .GetOrAdd(
                filePath,
                LastWriteTimeUtcOrNull)
        : LastWriteTimeUtcOrNull(filePath);

    private static DateTime? LastWriteTimeUtcOrNull(
        string path)
        => File.Exists(path)
        ? File.GetLastWriteTimeUtc(path)
        : null;

    private static IEnumerable<string> InputFiles(
        string fullProjectPath)
    {
        yield return fullProjectPath;

        var projectDirectory
            = Path.GetDirectoryName(fullProjectPath);

        if (projectDirectory is null)
        {
            yield break;
        }

        foreach (var directory in DirectoryWalk.Ancestors(projectDirectory))
        {
            foreach (string buildPropFileName in BuildPropFileNames)
            {
                yield return Path.Combine(
                    directory,
                    buildPropFileName);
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
                    Path.GetFullPath(projectPath)),
                out _);

        return IsAssetsStale(projectPath);
    }

    /// <summary>
    /// Gives the project's assets file the time a restore of the project started, once that
    /// succeeded. A restore that finds nothing to do leaves the file and its time alone, so a
    /// project file saved without a change that matters, as csf saves one it formats, would be
    /// newer than its assets for good, and every later run would restore it again. A project
    /// file saved while the restore ran stays the newer one.
    /// </summary>
    public static void MarkRestored(
        string projectPath,
        DateTime startedUtc)
    {
        if (!IsAssetsStaleNow(projectPath))
        {
            return;
        }

        var assetsPath
            = AssetsPathFor(projectPath);

        try
        {
            if (File.Exists(assetsPath))
            {
                File.SetLastWriteTimeUtc(
                    assetsPath,
                    startedUtc);
            }
        }
        catch (Exception exception)
        when (exception is IOException or UnauthorizedAccessException)
        {
            // The next run restores again, as it would have.
        }
    }

    /// <summary>
    /// Runs <c>dotnet restore</c> on a <c>.sln</c> or <c>.csproj</c>. A failed restore
    /// changes the output, so the result carries its first error line, for the run to say.
    /// </summary>
    public static RestoreResult Restore(
        string targetPath)
    {
        ProcessStartInfo processStartInfo
            = new(DotnetInstallation.Executable)
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };

        WithoutReusedNodes(processStartInfo);

        processStartInfo
            .ArgumentList
            .Add("restore");

        processStartInfo
            .ArgumentList
            .Add(targetPath);

        try
        {
            using var process
                = Process.Start(processStartInfo);

            if (process is null)
            {
                return new RestoreResult(
                    -1,
                    "dotnet could not be started");
            }

            // Both streams are drained before WaitForExit, or a restore that fills a pipe
            // buffer deadlocks.
            var standardErrorTask
                = process
                    .StandardError
                    .ReadToEndAsync();

            var standardOutputTask
                = process
                    .StandardOutput
                    .ReadToEndAsync();

            process.WaitForExit();

            var standardError
                = standardErrorTask.Result;

            var standardOutput
                = standardOutputTask.Result;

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
            return new RestoreResult(
                -1,
                $"dotnet could not be started: {exception.Message}");
        }
    }

    /// <summary>
    /// Keeps a child <c>dotnet</c> from leaving MSBuild nodes behind: a worker node kept
    /// alive for reuse inherits the child's redirected output and holds it open, so csf's
    /// read to the end waits minutes until the node times out.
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
    public bool Succeeded
        => ExitCode == 0;
}
