using Csf.Daemon.Transport;
using Xunit;

namespace Csf.Daemon.Tests;

public sealed class EndpointLockTests
    : IDisposable
{
    private readonly string _tempDir
        = Directory.CreateTempSubdirectory(
            "csf-lock-")
            .FullName;

    [Fact]
    public void A_Held_Lock_Refuses_A_Second_Holder_Until_It_Is_Let_Go()
    {
        var lockPath
            = Path.Combine(
                _tempDir,
                "global.sock.spawn.lock");

        using (var first = EndpointLock.TryAcquire(
            lockPath))
        {
            Assert.NotNull(
                first);

            Assert.Null(
                EndpointLock.TryAcquire(
                    lockPath));

            Assert.Throws<TimeoutException>(
                () => EndpointLock.Acquire(
                    lockPath,
                    TimeSpan.FromMilliseconds(
                        60)));
        }

        using var second
            = EndpointLock.TryAcquire(
                lockPath);

        Assert.NotNull(
            second);
    }

    [Fact]
    public void A_Lock_Under_A_Missing_Folder_Is_Taken_And_The_Folder_Made()
    {
        var lockFolder
            = Path
                .Combine(
                    _tempDir,
                    "csf");

        using var endpointLock
            = EndpointLock
                .TryAcquire(
                    Path
                        .Combine(
                            lockFolder,
                            "global.sock.spawn.lock"));

        Assert
            .NotNull(
                endpointLock);

        Assert
            .True(
                Directory
                    .Exists(
                        lockFolder));
    }

    // Null would send the caller waiting for a holder who is not there.
    [Fact]
    public void A_Lock_Whose_Folder_Cannot_Be_Made_Throws_Rather_Than_Reading_As_Held()
    {
        var fileWhereTheFolderGoes
            = Path
                .Combine(
                    _tempDir,
                    "csf");

        File
            .WriteAllText(
                fileWhereTheFolderGoes,
                "");

        Assert
            .ThrowsAny<IOException>(
                () => EndpointLock
                    .TryAcquire(
                        Path
                            .Combine(
                                fileWhereTheFolderGoes,
                                "global.sock.spawn.lock")));
    }

    public void Dispose()
    {
        Directory.Delete(
            _tempDir,
            recursive: true);
    }

    [Fact]
    public void The_Locks_Of_A_Socket_Path_Stand_Beside_It_And_Differ()
    {
        var spawn
            = EndpointLock.SpawnLockPath(
                "/run/user/1/csf/global.sock");

        var bind
            = EndpointLock.BindLockPath(
                "/run/user/1/csf/global.sock");

        Assert.Equal(
            "/run/user/1/csf/global.sock.spawn.lock",
            spawn);

        Assert.Equal(
            "/run/user/1/csf/global.sock.bind.lock",
            bind);
    }
}
