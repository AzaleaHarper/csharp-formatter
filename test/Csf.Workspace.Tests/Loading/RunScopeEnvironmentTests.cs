using Csf.Domain;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// What a run reads from its environment is read when the run begins, not once per process:
/// a daemon applies each client's environment to the run it serves. The diagnostics switches
/// are read at <see cref="RunScope.Begin"/>; the dotnet executable is found once per scope.
/// What a run says once, and what it counts, is the run's too: the next run says it again and
/// counts from zero.
/// </summary>
[Collection("RunScope")]
public sealed class RunScopeEnvironmentTests
{
    [Fact]
    public void A_New_Run_Counts_Its_Msbuild_Processes_From_Zero()
    {
        using (RunScope.Begin())
        {
            Assert
                .Equal(
                    0,
                    MSBuildEvaluator.ProcessCount);

            // A project that is not there is still one process the evaluator set out to start,
            // and it counts that one, as EvaluationResult.ProcessesStarted does.
            MSBuildEvaluator
                .Evaluate(
                    Path
                        .Combine(
                            Path.GetTempPath(),
                            "csf-run-scope-tests",
                            "Missing",
                            "Missing.csproj"));

            Assert
                .Equal(
                    1,
                    MSBuildEvaluator.ProcessCount);
        }

        using (RunScope.Begin())
        {
            Assert
                .Equal(
                    0,
                    MSBuildEvaluator.ProcessCount);

            Assert
                .Equal(
                    0,
                    MSBuildEvaluator.BatchedEvaluationCount);
        }
    }

    [Fact]
    public void A_New_Run_Reports_Its_Own_Phase_Time_Not_The_Last_Runs()
    {
        var phaseTimings
            = Environment
                .GetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS");

        try
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS",
                    "1");

            using (RunScope.Begin())
            {
                WorkspacePhaseTimers
                    .Add(
                        WorkspacePhase.MsBuildEval,
                        System
                            .Diagnostics
                            .Stopwatch
                            .GetTimestamp()
                            - System
                                .Diagnostics
                                .Stopwatch
                                .Frequency);

                Assert
                    .Contains(
                        "msbuildEval=1.0",
                        PhaseReport(),
                        StringComparison.Ordinal);
            }

            using (RunScope.Begin())
            {
                Assert
                    .Contains(
                        "msbuildEval=0.0",
                        PhaseReport(),
                        StringComparison.Ordinal);
            }
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS",
                    phaseTimings);

            using (RunScope.Begin())
            {
                // The switch is back to this process's own.
            }
        }
    }

    private static string PhaseReport()
    {
        StringWriter stringWriter
            = new();

        WorkspacePhaseTimers
            .Report(
                stringWriter);

        return stringWriter
            .ToString();
    }

    [Fact]
    public void A_New_Run_Says_Again_What_The_Last_Run_Said_Once()
    {
        using (RunScope.Begin())
        {
            Assert
                .True(
                    RunScope
                        .NotYetSaid(
                            "a warning"));

            Assert
                .False(
                    RunScope
                        .NotYetSaid(
                            "a warning"),
                    "a run said the same thing twice");

            Assert
                .True(
                    RunScope
                        .NotYetSaid(
                            "another warning"));
        }

        using (RunScope.Begin())
        {
            Assert
                .True(
                    RunScope
                        .NotYetSaid(
                            "a warning"),
                    "a new run was kept from saying what the run before it said");
        }
    }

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
    public void Outside_A_Run_Everything_Is_Said()
    {
        Assert
            .Null(
                RunScope.Active);

        Assert
            .True(
                RunScope
                    .NotYetSaid(
                        "a warning"));

        Assert
            .True(
                RunScope
                    .NotYetSaid(
                        "a warning"));
    }

    [Fact]
    public void The_Debug_References_Switch_Is_Read_When_A_Run_Begins()
    {
        var debugReferences
            = Environment
                .GetEnvironmentVariable(
                    "CSF_DEBUG_REFS");

        try
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_DEBUG_REFS",
                    "1");

            using (var first = RunScope.Begin())
            {
                Assert
                    .True(
                        first
                            .DebugReferences);
            }

            Environment
                .SetEnvironmentVariable(
                    "CSF_DEBUG_REFS",
                    null);

            using (var second = RunScope.Begin())
            {
                Assert
                    .False(
                        second
                            .DebugReferences);
            }
        }
        finally
        {
            Environment
                .SetEnvironmentVariable(
                    "CSF_DEBUG_REFS",
                    debugReferences);
        }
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
