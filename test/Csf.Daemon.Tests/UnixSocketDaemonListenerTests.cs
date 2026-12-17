using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

public sealed class UnixSocketDaemonListenerTests
    : IDisposable
{
    private readonly string _tempDir
        = Directory
            .CreateTempSubdirectory(
                "csf-listener-")
            .FullName;

    private string SocketPath
        => Path
            .Combine(
                _tempDir,
                "global.sock");

    [Fact]
    public void A_Second_Listener_Leaves_The_First_Ones_Socket_Alone_And_Fails_To_Start()
    {
        using UnixSocketDaemonListener first
            = new(
                SocketPath);

        first
            .Start();

        using UnixSocketDaemonListener second
            = new(
                SocketPath);

        var exception
            = Assert
                .Throws<DaemonEndpointInUseException>(
                    second
                        .Start);

        Assert
            .Equal(
                SocketPath,
                exception
                    .Endpoint);

        // The loser's disposal must not unlink the winner's socket either.
        second
            .Dispose();

        Assert
            .True(
                File
                    .Exists(
                        SocketPath));

        Assert
            .True(
                UnixSocketDaemonListener
                    .SomeoneAnswers(
                        SocketPath));
    }

    [Fact]
    public void A_Socket_File_Nobody_Answers_On_Is_Replaced()
    {
        // A daemon that died (kill -9) leaves its socket file behind, and nothing answers on
        // it. (A socket this process binds and disposes unlinks its file, so the leftover is
        // a plain file here; the process-level test kills a real daemon.)
        File
            .WriteAllText(
                SocketPath,
                "");

        Assert
            .True(
                File
                    .Exists(
                        SocketPath));

        Assert
            .False(
                UnixSocketDaemonListener
                    .SomeoneAnswers(
                        SocketPath));

        using UnixSocketDaemonListener listener
            = new(
                SocketPath);

        listener
            .Start();

        Assert
            .True(
                UnixSocketDaemonListener
                    .SomeoneAnswers(
                        SocketPath));

        listener
            .Dispose();

        Assert
            .False(
                File
                    .Exists(
                        SocketPath));
    }

    public void Dispose()
    {
        Directory
            .Delete(
                _tempDir,
                recursive: true);
    }
}
