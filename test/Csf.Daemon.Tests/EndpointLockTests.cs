using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

public sealed class EndpointLockTests
    : IDisposable
{
    private readonly string _tempDir
        = Directory
            .CreateTempSubdirectory(
                "csf-lock-")
            .FullName;

    [Fact]
    public void A_Held_Lock_Refuses_A_Second_Holder_Until_It_Is_Let_Go()
    {
        var lockPath
            = Path
                .Combine(
                    _tempDir,
                    "global.sock.spawn.lock");

        using (var first = EndpointLock.TryAcquire(lockPath))
        {
            Assert
                .NotNull(
                    first);

            Assert
                .Null(
                    EndpointLock
                        .TryAcquire(
                            lockPath));

            Assert
                .Throws<TimeoutException>(
                    () =>
                        EndpointLock
                            .Acquire(
                                lockPath,
                                TimeSpan
                                    .FromMilliseconds(
                                        60)));
        }

        using var second
            = EndpointLock
                .TryAcquire(
                    lockPath);

        Assert
            .NotNull(
                second);
    }

    public void Dispose()
    {
        Directory
            .Delete(
                _tempDir,
                recursive: true);
    }

    [Fact]
    public void The_Locks_Of_A_Socket_Path_Stand_Beside_It_And_Differ()
    {
        var spawn
            = EndpointLock
                .SpawnLockPath(
                    "/run/user/1/csf/global.sock");

        var bind
            = EndpointLock
                .BindLockPath(
                    "/run/user/1/csf/global.sock");

        Assert
            .Equal(
                "/run/user/1/csf/global.sock.spawn.lock",
                spawn);

        Assert
            .Equal(
                "/run/user/1/csf/global.sock.bind.lock",
                bind);
    }
}
