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

    /// <summary>The conventional assets-file location for a project.</summary>
    public static string AssetsPathFor(
        string projectPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, "obj", "project.assets.json");

    /// <summary>
    /// True when <paramref name="projectPath"/>'s <c>obj/project.assets.json</c> is
    /// missing, or older than the project file or any governing build-prop file.
    /// </summary>
    public static bool IsAssetsStale(
        string projectPath)
    {
        var fullProjectPath = Path.GetFullPath(
            projectPath);

        var assetsPath = AssetsPathFor(
            fullProjectPath);

        if (!File.Exists(
            assetsPath))
        {
            return true;
        }

        var assetsWriteTime = File.GetLastWriteTimeUtc(
            assetsPath);

        return InputFiles(
            fullProjectPath)
            .Where(
                File.Exists)
            .Any(inputFile => File.GetLastWriteTimeUtc(inputFile) > assetsWriteTime);
    }

    /// <summary>
    /// Runs <c>dotnet restore</c> on <paramref name="targetPath"/> (a <c>.sln</c> or
    /// <c>.csproj</c>). Returns <c>true</c> when restore exits 0.
    /// </summary>
    public static bool Restore(
        string targetPath)
    {
        var processStartInfo = new ProcessStartInfo(
            "dotnet")
        {
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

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
            using var process = Process.Start(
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
        when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // `dotnet` is not on PATH, or the process could not be started.
            return false;
        }
    }

    private static IEnumerable<string> InputFiles(
        string fullProjectPath)
    {
        yield return fullProjectPath;

        var projectDirectory = Path.GetDirectoryName(
            fullProjectPath);

        if (projectDirectory is null)
        {
            yield break;
        }

        foreach (var directory in DirectoryWalk.Ancestors(projectDirectory))
        {
            foreach (string buildPropFileName in BuildPropFileNames)
            {
                yield return Path.Combine(directory, buildPropFileName);
            }
        }
    }
}
