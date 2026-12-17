using System.Runtime.InteropServices;

namespace Csf.Workspace.Loading;

/// <summary>
/// Where .NET is installed on this machine: the dotnet roots to probe for reference packs, in
/// priority order, and the <c>dotnet</c> executable to run MSBuild with.
/// </summary>
/// <remarks>
/// The JIT build learns its root from the runtime it runs on; a NativeAOT binary runs on no
/// shared runtime, and must format as the JIT build does on the same machine. So the roots
/// are the same for both: <c>DOTNET_ROOT</c>, the running runtime's root, the root of the
/// <c>dotnet</c> on <c>PATH</c>, <c>~/.dotnet</c>, then the distributions' install folders.
/// </remarks>
internal static class DotnetInstallation
{
    private static readonly Lazy<string> ProcessExecutable
        = new(
            ResolveExecutable);

    /// <summary>
    /// The <c>dotnet</c> executable to start: the one on <c>PATH</c>, else the one in the first
    /// dotnet root that has it, else the bare name so the start fails with the usual message.
    /// Found once per run (<see cref="RunScope"/>), so a user who points at another SDK gets
    /// it on their next run rather than after a daemon restart.
    /// </summary>
    public static string Executable
        => RunScope.Active is { } runScope
            ? runScope
                .DotnetExecutable
                .Value
            : ProcessExecutable
                .Value;

    /// <summary>Every dotnet root on this machine, in priority order, each one existing.</summary>
    public static IEnumerable<string> Roots()
        => Roots(
            Environment
                .GetEnvironmentVariable(
                    "DOTNET_ROOT"),
            RuntimeRoot(),
            Environment
                .GetEnvironmentVariable(
                    "PATH"),
            Environment
                .GetEnvironmentVariable(
                    "HOME")
                ?? Environment
                    .GetEnvironmentVariable(
                        "USERPROFILE"),
            StandardRoots(),
            LooksLikeRoot);

    /// <summary>
    /// The ordering and de-duplication behind <see cref="Roots()"/>, with every machine fact
    /// passed in so a test can lay out installations of its own: <paramref name="isRoot"/> says
    /// whether a folder is an installation (<see cref="LooksLikeRoot"/> in production).
    /// </summary>
    public static IEnumerable<string> Roots(
        string? dotnetRoot,
        string? runtimeRoot,
        string? path,
        string? userHome,
        IEnumerable<string> standardRoots,
        Func<string, bool> isRoot)
    {
        HashSet<string> seen
            = new(
                StringComparer.Ordinal);

        foreach (var candidate in Candidates(
            dotnetRoot,
            path,
            runtimeRoot,
            standardRoots,
            userHome))
        {
            var root
                = candidate
                    .TrimEnd(
                        Path.DirectorySeparatorChar);

            if (root.Length > 0
                && seen
                    .Add(
                        root)
                && isRoot(
                    root))
            {
                yield return root;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="folder"/> is a .NET installation: it holds a <c>shared</c> or
    /// <c>packs</c> folder, or the <c>dotnet</c> executable. Walking three levels up from a
    /// NativeAOT binary's own folder lands anywhere, so the runtime-derived root must pass this.
    /// </summary>
    public static bool LooksLikeRoot(
        string folder)
        => Directory
            .Exists(
                Path
                    .Combine(
                        folder,
                        "shared"))
            || Directory
                .Exists(
                    Path
                        .Combine(
                            folder,
                            "packs"))
            || File
                .Exists(
                    Path
                        .Combine(
                            folder,
                            ExecutableName));

    private static string ExecutableName
        => OperatingSystem.IsWindows()
            ? "dotnet.exe"
            : "dotnet";

    private static IEnumerable<string> Candidates(
        string? dotnetRoot,
        string? path,
        string? runtimeRoot,
        IEnumerable<string> standardRoots,
        string? userHome)
    {
        if (!string
            .IsNullOrEmpty(
                dotnetRoot))
        {
            yield return dotnetRoot;
        }

        if (runtimeRoot is not null)
        {
            yield return runtimeRoot;
        }

        if (PathExecutableRoot(
                path) is { } pathRoot)
        {
            yield return pathRoot;
        }

        if (userHome is not null)
        {
            yield return Path
                .Combine(
                    userHome,
                    ".dotnet");
        }

        foreach (var standardRoot in standardRoots)
        {
            yield return standardRoot;
        }
    }

    // The folder of the dotnet executable the shell would run, with symbolic links followed to
    // the installation (/usr/bin/dotnet -> /usr/share/dotnet/dotnet on the usual packages).
    private static string? PathExecutableRoot(
        string? path)
    {
        if (string
            .IsNullOrEmpty(
                path))
        {
            return null;
        }

        foreach (var folder in path
            .Split(
                Path.PathSeparator,
                StringSplitOptions.RemoveEmptyEntries))
        {
            var executable
                = Path
                    .Combine(
                        folder,
                        ExecutableName);

            if (!File
                .Exists(
                    executable))
            {
                continue;
            }

            var target
                = FinalLinkTarget(
                    executable);

            return Path
                .GetDirectoryName(
                    target);
        }

        return null;
    }

    private static string FinalLinkTarget(
        string executable)
    {
        try
        {
            return new FileInfo(
                executable)
                .ResolveLinkTarget(
                    returnFinalTarget: true)
                ?.FullName
                ?? executable;
        }
        catch (IOException)
        {
            return executable;
        }
        catch (UnauthorizedAccessException)
        {
            return executable;
        }
    }

    // The root the running runtime lives in: <root>/shared/Microsoft.NETCore.App/<version>/ under
    // the JIT host. A NativeAOT binary reports its own folder here, and the walk up from it is no
    // installation, which LooksLikeRoot rejects.
    private static string? RuntimeRoot()
    {
        var runtimeDirectory
            = RuntimeEnvironment
                .GetRuntimeDirectory()
                .TrimEnd(
                    Path.DirectorySeparatorChar);

        var sharedVersion
            = Path
                .GetDirectoryName(
                    runtimeDirectory);

        var shared
            = Path
                .GetDirectoryName(
                    sharedVersion);

        return Path
            .GetDirectoryName(
                shared);
    }

    // The distributions' install folders, for a binary that runs on no runtime and sees no
    // DOTNET_ROOT: the Linux packages' and the installer scripts' roots, Homebrew's, Windows'.
    private static IEnumerable<string> StandardRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var folder in new[]
                {
                    Environment
                        .GetFolderPath(
                            Environment
                                .SpecialFolder
                                .ProgramFiles),
                    Environment
                        .GetFolderPath(
                            Environment
                                .SpecialFolder
                                .ProgramFilesX86),
                    Path
                        .Combine(
                            Environment
                                .GetFolderPath(
                                    Environment
                                        .SpecialFolder
                                        .LocalApplicationData),
                            "Microsoft"),
                })
            {
                if (folder.Length > 0)
                {
                    yield return Path
                        .Combine(
                            folder,
                            "dotnet");
                }
            }

            yield break;
        }

        yield return "/usr/share/dotnet";

        yield return "/usr/lib/dotnet";

        yield return "/usr/lib64/dotnet";

        yield return "/usr/local/share/dotnet";

        yield return "/opt/dotnet";

        yield return "/opt/homebrew/opt/dotnet/libexec";
    }

    internal static string ResolveExecutable()
    {
        var path
            = Environment
                .GetEnvironmentVariable(
                    "PATH");

        if (PathExecutableRoot(
                path) is not null)
        {
            return ExecutableName;
        }

        foreach (var root in Roots())
        {
            var executable
                = Path
                    .Combine(
                        root,
                        ExecutableName);

            if (File
                .Exists(
                    executable))
            {
                return executable;
            }
        }

        return ExecutableName;
    }
}
