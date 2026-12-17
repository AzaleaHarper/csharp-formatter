using System.Text.RegularExpressions;
using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The daemon's log file: beside its socket, truncated when opened, every line stamped with
/// the UTC time it was written, however the line arrived.
/// </summary>
public sealed partial class DaemonLogFileTests
    : IDisposable
{
    private readonly string _folder
        = Directory
            .CreateTempSubdirectory(
                "csf-log-")
            .FullName;

    public void Dispose()
        => Directory
            .Delete(
                _folder,
                recursive: true);

    [Fact]
    public void Open_Truncates_The_File_And_Stamps_Each_Line()
    {
        var path
            = Path
                .Combine(
                    _folder,
                    "csf-daemon.log");

        File
            .WriteAllText(
                path,
                "from the daemon before this one\n");

        using (var log = DaemonLogFile
            .Open(
                path))
        {
            log
                .WriteLine(
                    "csf daemon: socket=/run/csf/global.sock");

            log
                .Write(
                    "csf daemon: a run failed: ");

            log
                .WriteLine(
                    "boom\n   at Program.Main()");
        }

        var lines
            = File
                .ReadAllLines(
                    path);

        Assert
            .Equal(
                3,
                lines
                    .Length);

        Assert
            .All(
                lines,
                line => Assert
                    .Matches(
                        StampedLine(),
                        line));

        Assert
            .EndsWith(
                "csf daemon: socket=/run/csf/global.sock",
                lines[0],
                StringComparison.Ordinal);

        Assert
            .EndsWith(
                "csf daemon: a run failed: boom",
                lines[1],
                StringComparison.Ordinal);

        Assert
            .EndsWith(
                "   at Program.Main()",
                lines[2],
                StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z csf daemon: |^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z    at ")]
    private static partial Regex StampedLine();

    [Fact]
    public void PathFor_A_Pipe_Name_Is_In_The_Temp_Folder()
        => Assert
            .Equal(
                Path
                    .Combine(
                        Path.GetTempPath(),
                        "csf-csf-abc-global.log"),
                DaemonLogFile
                    .PathFor(
                        "csf-abc-global"));

    [Fact]
    public void PathFor_A_Socket_Path_Is_Beside_It()
        => Assert
            .Equal(
                Path
                    .Combine(
                        _folder,
                        "csf-daemon.log"),
                DaemonLogFile
                    .PathFor(
                        Path
                            .Combine(
                                _folder,
                                "global.sock")));
}
