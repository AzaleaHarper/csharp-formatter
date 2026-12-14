using System.Collections.Concurrent;
using System.Diagnostics;

namespace Csf.Workspace.Loading;

/// <summary>
/// Detects a stale or missing <c>project.assets.json</c> and, when asked, regenerates it
/// by shelling out to <c>dotnet restore</c>. Running <c>dotnet</c> as a subprocess is
/// AOT-safe — unlike <c>MSBuildWorkspace</c>, it does not load MSBuild via reflection
/// into this process.
/// </summary>
public static class RestoreInvoker
{
    private static readonly string[] BuildPropFileNames =
    [
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
    ];

    // Process-wide stat cache. Build-prop ancestors are shared across many projects;
    // without this every project would re-stat every ancestor (N projects * ~4
    // ancestors * 3 prop files = many redundant lstats per run). The cache lives for
    // the whole run — correct for a single CLI invocation, unsuitable for a daemon.
    // A null value means the file did not exist when first probed.
    private static readonly ConcurrentDictionary<string, DateTime?> StatCache
        = new(
            StringComparer.Ordinal);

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

    // File.GetLastWriteTimeUtc + File.Exists in one cached probe. Returns null when the
    // file does not exist at probe time; otherwise the file's last-write time.
    private static DateTime? CachedLastWriteTimeUtc(
        string filePath)
        => StatCache
            .GetOrAdd(
                filePath,
                static path =>
                    File
                        .Exists(
                            path)
                        ? File
                            .GetLastWriteTimeUtc(
                                path)
                        : null);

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
    /// Runs <c>dotnet restore</c> on <paramref name="targetPath"/> (a <c>.sln</c> or
    /// <c>.csproj</c>). Returns <c>true</c> when restore exits 0.
    /// </summary>
    public static bool Restore(
        string targetPath)
    {
        ProcessStartInfo processStartInfo
            = new(
                "dotnet")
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
                return false;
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

            _
                = standardErrorTask
                    .Result;

            _
                = standardOutputTask
                    .Result;

            return process.ExitCode == 0;
        }
        catch (Exception exception)
        when (exception is System.ComponentModel.Win32Exception
            or InvalidOperationException)
        {
            // `dotnet` is not on PATH, or the process could not be started.
            return false;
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
