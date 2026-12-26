using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf_required_version</c> through the csf binary: a repository that names this csf's
/// major and minor version is formatted, one that names another is left as it is with exit
/// 3 and the install line, and so is one whose value is no version.
/// </summary>
public sealed class RequiredVersionProcessTests
    : IDisposable
{
    private const string Lamp
        = "public class Lamp\n{\n  public bool IsOn;\n}\n";

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-required-version-")
            .FullName;

    public RequiredVersionProcessTests()
    {
        Directory.CreateDirectory(RuntimeDirectory);

        Directory.CreateDirectory(Work);

        File.WriteAllText(
            LampPath,
            Lamp);
    }

    private string LampPath
        => Path.Combine(
            Work,
            "Lamp.cs");

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string Work
        => Path.Combine(
            _root,
            "work");

    [Theory]
    [InlineData("banana")]
    [InlineData("3")]
    public async Task A_Value_That_Is_No_Version_Stops_The_Run_And_Leaves_The_File(
        string required)
    {
        Require(required);

        var run
            = await RunAsync();

        Assert.Equal(
            3,
            run.ExitCode);

        Assert.Contains(
            $"csf: csf_required_version = {required} is not a version",
            run.StandardError);

        Assert.Equal(
            Lamp,
            await File.ReadAllTextAsync(LampPath));
    }

    [Fact]
    public async Task Another_Version_Leaves_Standard_Output_Empty_So_An_Editor_Keeps_Its_Buffer()
    {
        var (major,
             minor,
             _)
            = await CsfProcess.VersionAsync(
                Work,
                RuntimeDirectory);

        var asked
            = $"{major}.{minor + 1}";

        Require(asked);

        var run
            = await CsfProcess.RunAsync(
                Work,
                [
                    "--no-daemon",
                    "--stdin",
                    "Lamp.cs",
                ],
                RuntimeDirectory,
                standardInput: Lamp);

        Assert.True(
            run.ExitCode == 3,
            run.ToString());

        Assert.Empty(run.StandardOutput);

        Assert.Contains(
            $"csf: this repository asks for csf {asked} ",
            run.StandardError);
    }

    [Fact]
    public async Task Another_Version_Stops_The_Check_With_Exit_3_Not_1()
    {
        var (major,
             minor,
             _)
            = await CsfProcess.VersionAsync(
                Work,
                RuntimeDirectory);

        Require($"{major}.{minor + 1}");

        var run
            = await RunAsync("--check");

        Assert.Equal(
            3,
            run.ExitCode);
    }

    [Theory]
    [InlineData(
        0,
        1)]
    [InlineData(
        1,
        0)]
    public async Task Another_Version_Stops_The_Run_With_The_Install_Line_And_Leaves_The_File(
        int majorsAhead,
        int minorsAhead)
    {
        var (major,
             minor,
             _)
            = await CsfProcess.VersionAsync(
                Work,
                RuntimeDirectory);

        var asked
            = $"{major + majorsAhead}.{minor + minorsAhead}";

        Require(asked);

        var run
            = await RunAsync();

        Assert.Equal(
            3,
            run.ExitCode);

        Assert.Contains(
            $"csf: this repository asks for csf {asked} (csf_required_version in .editorconfig); this is csf {major}.{minor}.",
            run.StandardError);

        Assert.Contains(
            OperatingSystem.IsWindows()
                ? $@"csf: install it with: .\scripts\install.ps1 -Version v{asked}.0"
                : $"csf: install it with: scripts/install.sh --version v{asked}.0",
            run.StandardError);

        Assert.Equal(
            Lamp,
            await File.ReadAllTextAsync(LampPath));
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    [Fact]
    public async Task The_Version_This_Csf_Is_Formats_The_File()
    {
        var (major,
             minor,
             _)
            = await CsfProcess.VersionAsync(
                Work,
                RuntimeDirectory);

        Require($"{major}.{minor}");

        var run
            = await RunAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "\n    public bool IsOn;\n",
            await File.ReadAllTextAsync(LampPath));
    }

    private void Require(
        string version)
        => File.WriteAllText(
            Path.Combine(
                Work,
                ".editorconfig"),
            $"root = true\n\n[*.cs]\ncsf_required_version = {version}\n");

    [Fact]
    public async Task Without_The_Key_The_File_Is_Formatted()
    {
        var run
            = await RunAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "\n    public bool IsOn;\n",
            await File.ReadAllTextAsync(LampPath));
    }

    private async Task<CsfRun> RunAsync(
        params string[] options)
        => await CsfProcess.RunAsync(
            Work,
            [
                "--no-daemon",
                ..options,
                ".",
            ],
            RuntimeDirectory);
}
