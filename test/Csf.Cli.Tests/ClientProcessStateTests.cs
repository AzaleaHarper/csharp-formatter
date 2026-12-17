using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run in the daemon sees its client's environment variables and working directory and no
/// others, and the daemon's own come back after it. Serialised with the other tests that
/// start processes: it changes the whole test process's environment for a moment.
/// </summary>
[Collection("DaemonParity")]
public sealed class ClientProcessStateTests
{
    [Fact]
    public void A_Client_Folder_That_Is_Gone_Leaves_The_Daemon_As_It_Was()
    {
        var daemonFolder
            = Directory.GetCurrentDirectory();

        var client
            = ClientProcessState.Current();

        client["CSF_TEST_NEVER_SET"]
            = "client";

        Assert
            .ThrowsAny<IOException>(
                () => ClientProcessState
                    .Apply(
                        client,
                        Path
                            .Combine(
                                Path.GetTempPath(),
                                $"csf-gone-{Guid.NewGuid():N}")));

        Assert
            .Null(
                Environment
                    .GetEnvironmentVariable(
                        "CSF_TEST_NEVER_SET"));

        Assert
            .Equal(
                daemonFolder,
                Directory.GetCurrentDirectory());
    }

    [Fact]
    public void A_Run_Sees_The_Client_Environment_And_Folder_Then_The_Daemon_Gets_Its_Own_Back()
    {
        var daemonOnly
            = $"CSF_TEST_DAEMON_{Guid.NewGuid():N}";

        var clientOnly
            = $"CSF_TEST_CLIENT_{Guid.NewGuid():N}";

        var folder
            = Directory
                .CreateTempSubdirectory(
                    "csf-client-")
                .FullName;

        var daemonFolder
            = Directory.GetCurrentDirectory();

        Environment
            .SetEnvironmentVariable(
                daemonOnly,
                "daemon");

        try
        {
            var client
                = ClientProcessState.Current();

            client
                .Remove(
                    daemonOnly);

            client[clientOnly]
                = "client";

            using (ClientProcessState
                .Apply(
                    client,
                    folder))
            {
                Assert
                    .Null(
                        Environment
                            .GetEnvironmentVariable(
                                daemonOnly));

                Assert
                    .Equal(
                        "client",
                        Environment
                            .GetEnvironmentVariable(
                                clientOnly));

                Assert
                    .Equal(
                        Path
                            .GetFullPath(
                                folder),
                        Path
                            .GetFullPath(
                                Directory.GetCurrentDirectory()));
            }

            Assert
                .Equal(
                    "daemon",
                    Environment
                        .GetEnvironmentVariable(
                            daemonOnly));

            Assert
                .Null(
                    Environment
                        .GetEnvironmentVariable(
                            clientOnly));

            Assert
                .Equal(
                    daemonFolder,
                    Directory.GetCurrentDirectory());
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    daemonOnly,
                    null);

            Directory
                .Delete(
                    folder);
        }
    }
}
