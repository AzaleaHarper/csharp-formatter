namespace Csf.Cli;

/// <summary>
/// The command that starts a daemon of this client's own build: the file to start and the
/// arguments that come before <c>daemon</c>. A csf run as an executable (the apphost or the
/// native build) starts itself again; one run as <c>dotnet csf.dll</c> must start
/// <c>dotnet &lt;path of csf.dll&gt; daemon</c>, since the process path alone is the dotnet
/// host, which with <c>daemon</c> as its first argument starts no daemon at all.
/// </summary>
public sealed record DaemonSpawnTarget(
    string FileName,
    IReadOnlyList<string> LeadingArguments)
{
    /// <summary>The target that is an executable started with no arguments of its own.</summary>
    public static DaemonSpawnTarget Executable(
        string fileName)
        => new(
            fileName,
            []);

    /// <summary>
    /// The target for a process at <paramref name="processPath"/> whose entry assembly is at
    /// <paramref name="entryAssemblyLocation"/>: the dotnet host with the assembly as its
    /// first argument when the process is the host, the process itself otherwise.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="processPath"/> is null (the runtime cannot say what process this is).</exception>
    public static DaemonSpawnTarget Resolve(
        string? processPath,
        string? entryAssemblyLocation)
    {
        if (processPath is null)
        {
            throw new InvalidOperationException(
                "Could not resolve the running csf executable path (Environment.ProcessPath is null).");
        }

        return IsDotnetHost(
            processPath)
            && !string.IsNullOrEmpty(
                entryAssemblyLocation)
            ? new DaemonSpawnTarget(
                processPath,
                [
                    entryAssemblyLocation,
                ])
            : Executable(
                processPath);
    }

    // The file name after the last separator of either kind, so a Windows path is read the
    // same on every platform, is `dotnet` or `dotnet.exe`.
    private static bool IsDotnetHost(
        string processPath)
    {
        var fileName
            = processPath[
                (processPath
                    .LastIndexOfAny(
                        [
                            '/',
                            '\\',
                        ])
                    + 1)..];

        if (fileName
            .EndsWith(
                ".exe",
                StringComparison.OrdinalIgnoreCase))
        {
            fileName
                = fileName[..^4];
        }

        return string.Equals(
            fileName,
            "dotnet",
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The target that starts this very csf again.</summary>
    public static DaemonSpawnTarget Self()
        => Resolve(
            Environment.ProcessPath,
            EntryAssemblyPath());

    // The entry assembly as the command line names it: under `dotnet csf.dll` the first
    // argument is csf.dll, as given, so it is made absolute here. (Assembly.Location is
    // empty in a single-file build and is not used.)
    private static string? EntryAssemblyPath()
    {
        var commandLine
            = Environment.GetCommandLineArgs();

        return commandLine.Length > 0
            && commandLine[0]
                .EndsWith(
                    ".dll",
                    StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(
                commandLine[0])
            : null;
    }

    /// <summary>The command as a shell would show it, for messages.</summary>
    public override string ToString()
        => string.Join(
            ' ',
            LeadingArguments
                .Prepend(
                    FileName));
}
