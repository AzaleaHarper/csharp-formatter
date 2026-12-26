using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf_required_version</c> for a run that a daemon does. What the daemon refuses has to
/// reach the terminal of the csf that asked, with exit 3 there; the daemon stays up, and reads
/// the key again for the next run. The daemon is started first and waited for, so the run goes
/// to it however busy the machine is.
/// </summary>
[Collection("DaemonParity")]
public sealed class RequiredVersionDaemonTests
    : IAsyncLifetime
{
    private const string Lamp
        = "public class Lamp\n{\n  public bool IsOn;\n}\n";

    private readonly DaemonFixture _daemon
        = new();

    private readonly string _work
        = Directory.CreateTempSubdirectory("csf-required-daemon-")
            .FullName;

    private string LampPath
        => Path.Combine(
            _work,
            "Lamp.cs");

    [LinuxFact]
    public async Task A_Daemon_Reads_The_Key_Again_For_Each_Run()
    {
        var (major,
             minor,
             _)
            = await CsfProcess.VersionAsync(
                _work,
                _daemon.XdgRuntimeDir);

        Require($"{major}.{minor + 1}");

        var refused
            = await RunAsync();

        Assert.True(
            refused.ExitCode == 3,
            refused.ToString());

        Require($"{major}.{minor}");

        var formatted
            = await RunAsync();

        Assert.True(
            formatted.ExitCode == 0,
            formatted.ToString());

        Assert.Contains(
            "\n    public bool IsOn;\n",
            await File.ReadAllTextAsync(LampPath),
            StringComparison.Ordinal);

        Require($"{major + 1}.0");

        var refusedAgain
            = await RunAsync();

        Assert.True(
            refusedAgain.ExitCode == 3,
            refusedAgain.ToString());

        Assert.Single(
            DaemonProcesses.WithRuntimeDirectory(_daemon.XdgRuntimeDir));
    }

    [LinuxFact]
    public async Task Another_Version_Is_Refused_At_The_Clients_Terminal_And_The_Daemon_Stays_Up()
    {
        var daemons
            = DaemonProcesses.WithRuntimeDirectory(_daemon.XdgRuntimeDir);

        Assert.Single(daemons);

        var (major,
             minor,
             _)
            = await CsfProcess.VersionAsync(
                _work,
                _daemon.XdgRuntimeDir);

        var asked
            = $"{major}.{minor + 1}";

        Require(asked);

        var run
            = await RunAsync();

        Assert.True(
            run.ExitCode == 3,
            run.ToString());

        Assert.Contains(
            $"csf: this repository asks for csf {asked} (csf_required_version in .editorconfig); this is csf {major}.{minor}.",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Contains(
            $"csf: install it with: scripts/install.sh --version v{asked}.0",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Equal(
            Lamp,
            await File.ReadAllTextAsync(LampPath));

        // The same daemon, not one the run started because the first had gone.
        Assert.Equal(
            daemons,
            DaemonProcesses.WithRuntimeDirectory(_daemon.XdgRuntimeDir));
    }

    private void Require(
        string version)
        => File.WriteAllText(
            Path.Combine(
                _work,
                ".editorconfig"),
            $"root = true\n\n[*.cs]\ncsf_required_version = {version}\n");

    // A run of the client as a user starts it; that a daemon did it shows in what the client
    // does not say.
    private async Task<CsfRun> RunAsync()
    {
        var run
            = await CsfProcess.RunAsync(
                _work,
                [
                    ".",
                ],
                _daemon.XdgRuntimeDir);

        Assert.DoesNotContain(
            "daemon unavailable",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            Program.BusyFallbackMessage,
            run.StandardError,
            StringComparison.Ordinal);

        return run;
    }

    public async Task DisposeAsync()
    {
        // One a run started itself, should the fixture's daemon have gone.
        DaemonProcesses.Kill(
            DaemonProcesses.WithRuntimeDirectory(_daemon.XdgRuntimeDir));

        await _daemon.DisposeAsync();

        Directory.Delete(
            _work,
            recursive: true);
    }

    public async Task InitializeAsync()
    {
        await File.WriteAllTextAsync(
            LampPath,
            Lamp);

        await _daemon.InitializeAsync();
    }
}
