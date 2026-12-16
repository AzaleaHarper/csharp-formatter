using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Pure-function tests for <see cref="DaemonPidFile"/>: where the pid file of an endpoint
/// lives, that a write is read back as this process, and that unreadable or missing files
/// read as "no daemon" rather than throwing.
/// </summary>
public sealed class DaemonPidFileTests
    : IDisposable
{
    private readonly string _tempDir
        = Directory
            .CreateTempSubdirectory(
                "csf-pidfile-")
            .FullName;

    [Fact]
    public void A_Rooted_Endpoint_Keeps_Its_Pid_File_Beside_Itself()
    {
        var endpoint
            = Path
                .Combine(
                    _tempDir,
                    "global.sock");

        Assert
            .Equal(
                $"{endpoint}.pid",
                DaemonPidFile
                    .PathFor(
                        endpoint));
    }

    [Fact]
    public void An_Unrooted_Endpoint_Keeps_Its_Pid_File_In_The_Temp_Directory_Under_The_Csf_Prefix()
    {
        Assert
            .Equal(
                Path
                    .Combine(
                        Path.GetTempPath(),
                        "csf-my-pipe.pid"),
                DaemonPidFile
                    .PathFor(
                        "my-pipe"));
    }

    [Fact]
    public void Delete_Of_A_Missing_File_Is_Silent()
    {
        var endpoint
            = Endpoint();

        Assert
            .False(
                File
                    .Exists(
                        DaemonPidFile
                            .PathFor(
                                endpoint)));

        DaemonPidFile
            .Delete(
                endpoint);
    }

    [Fact]
    public void Delete_Removes_The_Pid_File()
    {
        var endpoint
            = Endpoint();

        DaemonPidFile
            .Write(
                endpoint);

        DaemonPidFile
            .Delete(
                endpoint);

        Assert
            .False(
                File
                    .Exists(
                        DaemonPidFile
                            .PathFor(
                                endpoint)));

        Assert
            .Null(
                DaemonPidFile
                    .Read(
                        endpoint));
    }

    [Fact]
    public void Delete_Under_A_Missing_Directory_Is_Silent()
    {
        DaemonPidFile
            .Delete(
                Path
                    .Combine(
                        _tempDir,
                        "no-such-dir",
                        "global.sock"));
    }

    public void Dispose()
    {
        Directory
            .Delete(
                _tempDir,
                recursive: true);
    }

    [Fact]
    public void Read_Of_A_Missing_File_Is_Null()
    {
        Assert
            .Null(
                DaemonPidFile
                    .Read(
                        Endpoint()));
    }

    [Fact]
    public void Read_Of_Garbage_Content_Is_Null()
    {
        var endpoint
            = Endpoint();

        File
            .WriteAllText(
                DaemonPidFile
                    .PathFor(
                        endpoint),
                "not a pid");

        Assert
            .Null(
                DaemonPidFile
                    .Read(
                        endpoint));
    }

    [Fact]
    public void Read_Trims_Whitespace_Around_The_Pid()
    {
        var endpoint
            = Endpoint();

        File
            .WriteAllText(
                DaemonPidFile
                    .PathFor(
                        endpoint),
                "  4242\n");

        Assert
            .Equal(
                4242,
                DaemonPidFile
                    .Read(
                        endpoint));
    }

    [Fact]
    public void Write_Records_This_Process_And_Read_Returns_It()
    {
        var endpoint
            = Endpoint();

        DaemonPidFile
            .Write(
                endpoint);

        Assert
            .Equal(
                Environment.ProcessId,
                DaemonPidFile
                    .Read(
                        endpoint));
    }

    private string Endpoint()
        => Path
            .Combine(
                _tempDir,
                "global.sock");
}
