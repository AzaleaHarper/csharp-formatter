using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf_required_version</c>: the same major and minor version runs, any other stops with
/// the install line for the version asked for, and a value that is no version stops too.
/// </summary>
public sealed class RequiredVersionTests
{
    [Fact]
    public void A_Csf_That_Does_Not_Know_Its_Version_Stops()
        => Assert.NotNull(
            RequiredVersion.Refusal(
                "0.3",
                "unknown",
                onWindows: false));

    [Theory]
    [InlineData(
        "0.3",
        "0.4.0",
        "v0.3.0")]
    [InlineData(
        "0.3",
        "1.3.0-dev+1a2b3c4d5",
        "v0.3.0")]
    [InlineData(
        "0.3.7",
        "0.10.1",
        "v0.3.7")]
    public void A_Newer_Csf_Stops_With_The_Install_Line_For_The_Version_Asked_For(
        string required,
        string running,
        string tag)
        => Assert.Equal(
            $"csf: this repository asks for csf {required[..3]} (csf_required_version in .editorconfig); this is csf {running}\ncsf: install it with: scripts/install.sh --version {tag}",
            RequiredVersion.Refusal(
                required,
                running,
                onWindows: false));

    [Fact]
    public void A_Run_Whose_Files_Name_No_Version_Goes_On()
        => Assert.Null(
            RequiredVersion.RefusalFor(
                [
                    new Dictionary<string, string>(),
                    new Dictionary<string, string>
                    {
                        ["csf_reorder_members"] = "false",
                    },
                ],
                "0.3.0"));

    [Theory]
    [InlineData("banana")]
    [InlineData("3")]
    [InlineData("0.3.x")]
    [InlineData("")]
    [InlineData("v0.3")]
    [InlineData("0.3.0.1")]
    [InlineData("-1.2")]
    [InlineData("0..3")]
    public void A_Value_That_Is_No_Version_Stops_The_Run(
        string required)
        => Assert.Equal(
            $"csf: csf_required_version = {required} is not a version; write major.minor, as in csf_required_version = 1.2",
            RequiredVersion.Refusal(
                required,
                "0.3.0",
                onWindows: false));

    [Theory]
    [InlineData(
        "0.3",
        "0.2.0+1a2b3c4d5",
        "v0.3.0")]
    [InlineData(
        "0.3",
        "0.2.9",
        "v0.3.0")]
    [InlineData(
        "1.0",
        "0.9.0",
        "v1.0.0")]
    [InlineData(
        "0.3.2",
        "0.2.0",
        "v0.3.2")]
    public void An_Older_Csf_Stops_With_The_Install_Line_For_The_Version_Asked_For(
        string required,
        string running,
        string tag)
        => Assert.Equal(
            $"csf: this repository asks for csf {required[..3]} (csf_required_version in .editorconfig); this is csf {running}\ncsf: install it with: scripts/install.sh --version {tag}",
            RequiredVersion.Refusal(
                required,
                running,
                onWindows: false));

    [Fact]
    public void On_Windows_The_Install_Line_Is_The_PowerShell_Script()
        => Assert.EndsWith(
            @"csf: install it with: .\scripts\install.ps1 -Version v0.3.0",
            RequiredVersion.Refusal(
                "0.3",
                "0.2.0",
                onWindows: true));

    [Fact]
    public void One_File_That_Names_Another_Version_Stops_The_Run()
        => Assert.StartsWith(
            "csf: this repository asks for csf 0.4 ",
            RequiredVersion.RefusalFor(
                [
                    new Dictionary<string, string>
                    {
                        ["csf_required_version"] = "0.3",
                    },
                    new Dictionary<string, string>(),
                    new Dictionary<string, string>
                    {
                        ["csf_required_version"] = "0.4",
                    },
                ],
                "0.3.0"));

    [Theory]
    [InlineData(
        "0.3",
        "0.3.0")]
    [InlineData(
        "0.3",
        "0.3.7+1a2b3c4d5")]
    [InlineData(
        "0.3",
        "0.3.0-dev+1a2b3c4d5-dirty")]
    [InlineData(
        "0.3.2",
        "0.3.0")]
    [InlineData(
        " 0.3 ",
        "0.3.1")]
    [InlineData(
        "10.20",
        "10.20.30")]
    public void The_Same_Major_And_Minor_Version_Runs(
        string required,
        string running)
        => Assert.Null(
            RequiredVersion.Refusal(
                required,
                running,
                onWindows: false));
}
