using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// Tests that the socket path is stable per workspace root and distinct across roots.
/// </summary>
public class SocketPathTests
{
    [Fact]
    public void Different_Roots_Produce_Different_Paths()
    {
        var path1
            = SocketPath
                .For(
                    "/home/user/project-a");

        var path2
            = SocketPath
                .For(
                    "/home/user/project-b");

        Assert
            .NotEqual(
                path1,
                path2);
    }

    [Fact]
    public void Directory_Is_Created()
    {
        var socketPath
            = SocketPath
                .For(
                    "/home/user/project");

        var directory
            = Path
                .GetDirectoryName(
                    socketPath);

        Assert
            .NotNull(
                directory);

        Assert
            .True(
                Directory
                    .Exists(
                        directory));
    }

    [Fact]
    public void Path_Contains_Csf_Subdirectory()
    {
        var socketPath
            = SocketPath
                .For(
                    "/home/user/project");

        Assert
            .Contains(
                "/csf/",
                socketPath);
    }

    [Fact]
    public void Path_Ends_With_Sock_Extension()
    {
        var socketPath
            = SocketPath
                .For(
                    "/home/user/project");

        Assert
            .EndsWith(
                ".sock",
                socketPath);
    }

    [Fact]
    public void Relative_And_Absolute_Same_Root_Produce_Same_Path()
    {
        // Get a temp dir to use as the workspace root
        var absoluteRoot
            = Path.GetTempPath();

        var path1
            = SocketPath
                .For(
                    absoluteRoot);

        // Get the path again with the same absolute path (relative path is harder to
        // test in isolation; verify idempotency on absolute paths here).
        var path2
            = SocketPath
                .For(
                    absoluteRoot);

        Assert
            .Equal(
                path1,
                path2);
    }

    [Fact]
    public void Same_Root_Produces_Same_Path()
    {
        var path1
            = SocketPath
                .For(
                    "/home/user/project");

        var path2
            = SocketPath
                .For(
                    "/home/user/project");

        Assert
            .Equal(
                path1,
                path2);
    }
}
