using Csf.Domain;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// What a run reads from its environment is read when the run begins, not once per process:
/// a daemon applies each client's environment to the run it serves. The timing switches are
/// read at <see cref="RunScope.Begin"/>; the dotnet executable is found once per scope.
/// </summary>
public sealed class RunScopeEnvironmentTests
{
    [Fact]
    public void Each_Scope_Finds_The_Dotnet_Executable_For_Itself()
    {
        using var first
            = RunScope.Begin();

        Assert
            .False(
                first
                    .DotnetExecutable
                    .IsValueCreated);

        var executable
            = DotnetInstallation.Executable;

        Assert
            .True(
                first
                    .DotnetExecutable
                    .IsValueCreated);

        Assert
            .Same(
                executable,
                DotnetInstallation.Executable);

        using var second
            = RunScope.Begin();

        Assert
            .False(
                second
                    .DotnetExecutable
                    .IsValueCreated,
                "a new run reused the dotnet of the run before it");
    }

    [Fact]
    public void The_Timing_Switches_Are_Read_When_A_Run_Begins()
    {
        var phaseTimings
            = Environment
                .GetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS");

        var fineTimings
            = Environment
                .GetEnvironmentVariable(
                    "CSF_FINE_TIMINGS");

        try
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS",
                    "1");

            Environment
                .SetEnvironmentVariable(
                    "CSF_FINE_TIMINGS",
                    "1");

            using (RunScope.Begin())
            {
                Assert
                    .True(
                        WorkspacePhaseTimers.Enabled);

                Assert
                    .True(
                        PerfTimers.Enabled);
            }

            Environment
                .SetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS",
                    null);

            Environment
                .SetEnvironmentVariable(
                    "CSF_FINE_TIMINGS",
                    null);

            using (RunScope.Begin())
            {
                Assert
                    .False(
                        WorkspacePhaseTimers.Enabled);

                Assert
                    .False(
                        PerfTimers.Enabled);
            }
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS",
                    phaseTimings);

            Environment
                .SetEnvironmentVariable(
                    "CSF_FINE_TIMINGS",
                    fineTimings);

            using (RunScope.Begin())
            {
                // The switches are back to this process's own.
            }
        }
    }
}
