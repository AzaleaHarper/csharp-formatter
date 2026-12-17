using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the daemon-default routing decision and the in-process
/// formatter that backs both the <c>--no-daemon</c> opt-out and the
/// daemon-unavailable fallback.
/// </summary>
/// <remarks>
/// <see cref="Program.ShouldUseDaemon"/> is the single seam for the
/// options-to-branch decision, and <see cref="Program.RunInProcessAsync"/> is the
/// fallback target — exercised directly here so the in-process path is verified
/// without standing up a daemon socket.
/// <para>
/// The fallback itself (<c>csf: daemon unavailable …</c>, then the in-process run) is
/// exercised through the csf process by <see cref="DaemonSilentProcessTests"/> and
/// <see cref="DaemonBusyProcessTests"/>.
/// </para>
/// <para>
/// In the same non-parallel <c>CommandLineEnv</c> collection as the env tests:
/// <see cref="ShouldUseDaemon_Is_True_By_Default"/> calls
/// <see cref="CommandLineOptions.Parse"/> with no flag, so it must not race a
/// sibling that has <c>CSF_NO_DAEMON</c> set.
/// </para>
/// </remarks>
[Collection("CommandLineEnv")]
public sealed class ProgramRoutingTests
{
    // The input from golden case 020-method-empty: a single line csf expands to
    // a multi-line member, so "the formatter changed the file" is unambiguous.
    private const string UnformattedSource
        = "public class C{public void M(){}}";

    [Fact]
    public async Task RunInProcessAsync_In_Check_Mode_Reports_Drift_Without_Writing()
    {
        var file
            = WriteTempSource(
                UnformattedSource);

        try
        {
            var exitCode
                = await Program.RunInProcessAsync(
                    OptionsFor(
                        "--no-daemon",
                        "--check",
                        file),
                    [
                        file,
                    ]);

            // --check exits 1 when changes WOULD be made, and the file is untouched.
            Assert.Equal(
                1,
                exitCode);

            Assert.Equal(
                UnformattedSource,
                await File.ReadAllTextAsync(
                    file));
        }
        finally
        {
            File.Delete(
                file);
        }
    }

    [Fact]
    public async Task RunInProcessAsync_Reformats_The_File_In_Place()
    {
        var file
            = WriteTempSource(
                UnformattedSource);

        try
        {
            var exitCode
                = await Program.RunInProcessAsync(
                    OptionsFor(
                        "--no-daemon",
                        file),
                    [
                        file,
                    ]);

            Assert.Equal(
                0,
                exitCode);

            // The in-process formatter rewrote the file (csf expands the single
            // line into a multi-line member, so the byte count grows).
            Assert.NotEqual(
                UnformattedSource,
                await File.ReadAllTextAsync(
                    file));
        }
        finally
        {
            File.Delete(
                file);
        }
    }

    private static string WriteTempSource(
        string content)
    {
        var file
            = Path.Combine(
                Path.GetTempPath(),
                $"csf-routing-{Guid.NewGuid():N}.cs");

        File.WriteAllText(
            file,
            content);

        return file;
    }

    [Fact]
    public void ShouldUseDaemon_Is_False_When_No_Daemon_Set()
        => Assert.False(
            Program.ShouldUseDaemon(
                OptionsFor(
                    "--no-daemon",
                    "x.cs")));

    [Fact]
    public void ShouldUseDaemon_Is_True_By_Default()
        => Assert.True(
            Program.ShouldUseDaemon(
                OptionsFor(
                    "x.cs")));

    private static CommandLineOptions OptionsFor(
        params string[] args)
        => CommandLineOptions.Parse(
            args);
}
