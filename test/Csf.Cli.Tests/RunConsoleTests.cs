using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon's console writers send each write to the run whose async flow makes it, and
/// writes outside any run to the daemon's own console.
/// </summary>
public sealed class RunConsoleTests
{
    [Fact]
    public async Task Each_Run_Writes_To_Its_Own_Streams_And_The_Rest_To_The_Daemon()
    {
        StringWriter daemonOutput
            = new();

        StringWriter daemonError
            = new();

        RunConsole output
            = new(
                daemonOutput,
                isError: false);

        RunConsole error
            = new(
                daemonError,
                isError: true);

        TaskCompletionSource bothStarted
            = new(
                TaskCreationOptions.RunContinuationsAsynchronously);

        var started
            = 0;

        async Task<(string Error, string Output)> RunAsync(
            string name)
        {
            StringWriter runError
                = new();

            StringWriter runOutput
                = new();

            using (RunConsole
                .Use(
                    runError,
                    runOutput))
            {
                if (Interlocked.Increment(ref started) == 2)
                {
                    bothStarted
                        .SetResult();
                }

                // Both runs are under way before either writes.
                await bothStarted
                    .Task;

                await Task
                    .Run(
                        () =>
                            {
                                output
                                    .WriteLine(
                                        $"{name} out");

                                error
                                    .Write(
                                        $"{name} err");
                            });
            }

            return (
                runError
                    .ToString(),
                runOutput
                    .ToString());
        }

        var first
            = RunAsync(
                "first");

        var second
            = RunAsync(
                "second");

        output
            .Write(
                "daemon");

        Assert
            .Equal(
                (
                    "first err",
                    $"first out{Environment.NewLine}"),
                await first);

        Assert
            .Equal(
                (
                    "second err",
                    $"second out{Environment.NewLine}"),
                await second);

        Assert
            .Equal(
                "daemon",
                daemonOutput
                    .ToString());

        Assert
            .Equal(
                "",
                daemonError
                    .ToString());
    }
}
