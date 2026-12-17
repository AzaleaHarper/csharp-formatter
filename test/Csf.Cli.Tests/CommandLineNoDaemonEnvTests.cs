using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Pins the <c>CSF_NO_DAEMON</c> environment opt-out: a CI runner or
/// test harness that cannot rewrite argv can still force in-process formatting by
/// exporting the variable, and it composes with the <c>--no-daemon</c> flag.
/// </summary>
/// <remarks>
/// These tests mutate a process-global environment variable, so they run in their
/// own non-parallel collection (<see cref="CommandLineEnvCollection"/>) to avoid
/// racing other tests that call <see cref="CommandLineOptions.Parse"/> and read the
/// same variable. Each test saves and restores the prior value.
/// </remarks>
[Collection("CommandLineEnv")]
public sealed class CommandLineNoDaemonEnvTests
{
    private const string EnvName
        = "CSF_NO_DAEMON";

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("False")]
    public void Csf_No_Daemon_Env_Falsey_Or_Empty_Leaves_No_Daemon_Off(
        string value)
        => WithEnv(
            () => Assert
                .False(
                    CommandLineOptions
                        .Parse(
                            [
                                "x.cs"
                            ])
                        .NoDaemon),
            value);

    [Fact]
    public void Csf_No_Daemon_Env_Sets_No_Daemon()
        => WithEnv(
            () => Assert
                .True(
                    CommandLineOptions
                        .Parse(
                            [
                                "x.cs"
                            ])
                        .NoDaemon),
            "1");

    [Fact]
    public void Csf_No_Daemon_Env_Truthy_Non_Numeric_Sets_No_Daemon()
        => WithEnv(
            () => Assert
                .True(
                    CommandLineOptions
                        .Parse(
                            [
                                "x.cs"
                            ])
                        .NoDaemon),
            "yes");

    // Default state: no flag AND no env leaves NoDaemon off, so the daemon path is
    // chosen. Asserted here (env forced null) rather than in CommandLineTests so it
    // is serialised against the env-mutating tests and can never observe a stray
    // CSF_NO_DAEMON from a concurrently-running sibling.
    [Fact]
    public void Default_No_Flag_No_Env_Leaves_No_Daemon_Off()
        => WithEnv(
            () => Assert
                .False(
                    CommandLineOptions
                        .Parse(
                            [
                                "x.cs"
                            ])
                        .NoDaemon),
            null);

    // The flag and the env compose: the flag alone still forces in-process even
    // when the env is unset, so the env never has to be present to opt out.
    [Fact]
    public void Flag_Sets_No_Daemon_Even_When_Env_Unset()
        => WithEnv(
            () => Assert
                .True(
                    CommandLineOptions
                        .Parse(
                            [
                                "--no-daemon",
                                "x.cs"
                            ])
                        .NoDaemon),
            null);

    private static void WithEnv(
        Action action,
        string? value)
    {
        var original
            = Environment
                .GetEnvironmentVariable(
                    EnvName);

        Environment
            .SetEnvironmentVariable(
                EnvName,
                value);

        try
        {
            action();
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    EnvName,
                    original);
        }
    }
}

/// <summary>
/// Non-parallel collection for tests that mutate the process-global
/// <c>CSF_NO_DAEMON</c> environment variable. xUnit serialises every test in a
/// collection that carries <see cref="CollectionDefinitionAttribute.DisableParallelization"/>,
/// so these never race a concurrent <see cref="CommandLineOptions.Parse"/>.
/// </summary>
// CA1711 flags the "Collection" suffix, but xUnit's [CollectionDefinition]
// convention requires exactly that suffix — the class name IS the collection
// name token.
#pragma warning disable CA1711
[CollectionDefinition(
    "CommandLineEnv",
    DisableParallelization = true)]
public sealed class CommandLineEnvCollection;
#pragma warning restore CA1711
