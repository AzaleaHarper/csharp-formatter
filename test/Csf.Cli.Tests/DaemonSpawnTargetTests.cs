using Xunit;

namespace Csf.Cli.Tests;

public sealed class DaemonSpawnTargetTests
{
    [Fact]
    public void A_Csf_Run_As_An_Executable_Starts_The_Executable()
    {
        var target
            = DaemonSpawnTarget
                .Resolve(
                    "/opt/csf/csf",
                    "/opt/csf/csf.dll");

        Assert
            .Equal(
                "/opt/csf/csf",
                target
                    .FileName);

        Assert
            .Empty(
                target
                    .LeadingArguments);

        Assert
            .Equal(
                "/opt/csf/csf",
                target
                    .ToString());
    }

    [Fact]
    public void A_Csf_Run_As_Dotnet_Csf_Dll_Starts_The_Host_With_The_Assembly()
    {
        var target
            = DaemonSpawnTarget
                .Resolve(
                    "/usr/share/dotnet/dotnet",
                    "/opt/csf/csf.dll");

        Assert
            .Equal(
                "/usr/share/dotnet/dotnet",
                target
                    .FileName);

        Assert
            .Equal(
                [
                    "/opt/csf/csf.dll"
                ],
                target
                    .LeadingArguments);

        Assert
            .Equal(
                "/usr/share/dotnet/dotnet /opt/csf/csf.dll",
                target
                    .ToString());
    }

    [Fact]
    public void A_Host_Without_An_Entry_Assembly_Location_Is_Started_As_Is()
    {
        // A single-file or native build reports no assembly location; it starts itself.
        var target
            = DaemonSpawnTarget
                .Resolve(
                    "/opt/csf/csf",
                    "");

        Assert
            .Empty(
                target
                    .LeadingArguments);
    }

    [Fact]
    public void No_Process_Path_Is_An_Error()
    {
        Assert
            .Throws<InvalidOperationException>(
                () => DaemonSpawnTarget
                    .Resolve(
                        null,
                        "/opt/csf/csf.dll"));
    }

    [Fact]
    public void The_Windows_Host_Is_Recognised_By_Its_Name()
    {
        var target
            = DaemonSpawnTarget
                .Resolve(
                    @"C:\Program Files\dotnet\dotnet.exe",
                    @"C:\tools\csf\csf.dll");

        Assert
            .Equal(
                [
                    @"C:\tools\csf\csf.dll"
                ],
                target
                    .LeadingArguments);
    }
}
