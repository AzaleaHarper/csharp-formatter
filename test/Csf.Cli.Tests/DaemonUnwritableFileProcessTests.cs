using System.Runtime.Versioning;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run through the daemon on a file csf cannot write, next to one it can: the error is
/// reported for the one, the other is formatted, the run exits 2, and the daemon lives on to
/// serve the next run. The file is made read-only; a privileged process writes read-only
/// files regardless, so under root the run (and the daemon it starts) drops that power
/// with <c>setpriv</c>.
/// </summary>
[Collection("DaemonParity")]
[SupportedOSPlatform("linux")]
public sealed class DaemonUnwritableFileProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-unwritable-")
            .FullName;

    public DaemonUnwritableFileProcessTests()
    {
        Directory
            .CreateDirectory(
                RuntimeDirectory);

        Directory
            .CreateDirectory(
                Work);
    }

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    public void Dispose()
    {
        DaemonProcesses
            .Kill(
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));

        foreach (var file in Directory
            .EnumerateFiles(
                Work))
        {
            File
                .SetUnixFileMode(
                    file,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Directory
            .Delete(
                _root,
                recursive: true);
    }

    [Fact]
    public async Task The_Daemon_Reports_The_File_Formats_The_Other_And_Lives_On()
    {
        var readOnly
            = WriteSource(
                "Ro.cs");

        var writable
            = WriteSource(
                "Ok.cs");

        File
            .SetUnixFileMode(
                readOnly,
                UnixFileMode.UserRead
                    | UnixFileMode.GroupRead
                    | UnixFileMode.OtherRead);

        var command
            = Unprivileged();

        var first
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "."
                    ],
                    RuntimeDirectory,
                    command: command);

        Assert
            .True(
                first.ExitCode == 2,
                first
                    .ToString());

        Assert
            .Contains(
                "error: <copy>/Ro.cs: ",
                first
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .DoesNotContain(
                "daemon unavailable",
                first
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .DoesNotContain(
                "X{get;set;}",
                File
                    .ReadAllText(
                        writable),
                StringComparison.Ordinal);

        Assert
            .Contains(
                "X{get;set;}",
                File
                    .ReadAllText(
                        readOnly),
                StringComparison.Ordinal);

        var daemons
            = DaemonProcesses
                .WithRuntimeDirectory(
                    RuntimeDirectory);

        Assert
            .True(
                daemons.Count == 1,
                $"{daemons.Count} daemons after the run: {string.Join(", ", daemons)}");

        // The same daemon serves the next run: it did not crash on the file.
        var second
            = await CsfProcess
                .RunAsync(
                    Work,
                    [
                        "--check",
                        readOnly
                    ],
                    RuntimeDirectory,
                    command: command);

        Assert
            .True(
                second.ExitCode == 1,
                second
                    .ToString());

        Assert
            .DoesNotContain(
                "daemon unavailable",
                second
                    .StandardError,
                StringComparison.Ordinal);

        Assert
            .Equal(
                daemons,
                DaemonProcesses
                    .WithRuntimeDirectory(
                        RuntimeDirectory));
    }

    private string WriteSource(
        string name)
    {
        var path
            = Path
                .Combine(
                    Work,
                    name);

        File
            .WriteAllText(
                path,
                "namespace N;\n\npublic class C\n{\n    public int X{get;set;}\n}\n");

        return path;
    }

    // The csf command for a process that cannot write a read-only file: csf itself for an
    // ordinary user; under root, csf with the override capabilities dropped for it and
    // every process it starts.
    private static IReadOnlyList<string> Unprivileged()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return [
                CsfBinaryPath.Resolve()
            ];
        }

        var setpriv
            = (Environment
                .GetEnvironmentVariable(
                    "PATH")
                ?? "")
                .Split(
                    Path.PathSeparator)
                .Select(
                    folder => Path
                        .Combine(
                            folder,
                            "setpriv"))
                .FirstOrDefault(
                    File.Exists)
                ?? throw new InvalidOperationException(
                    "this test runs as root and needs setpriv (util-linux) to make a file unwritable");

        return [
            setpriv,
            "--bounding-set",
            "-dac_override,-fowner",
            CsfBinaryPath.Resolve()
        ];
    }
}
