using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A file the reorder pre-pass rewrote and the reformat then failed on (the round-trip
/// guard) keeps the reorder — a declaration's reorder must land together with its call
/// sites in other files — but the run must not exit 0: the file is not formatted, and a
/// <c>--check</c> on it fails. Before this the run printed a warning, reported the file
/// as formatted and exited 0, hiding the failure from CI and hooks. The failure is forced
/// through <see cref="RoundTripCheck.ForcedFailureReasonForTesting"/>; the input is a
/// plain struct whose constructor the member reorder moves above the property.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class ReorderRoundTripFailureProcessTests
    : IDisposable
{
    private const string ForcedReason
        = "forced by the test";

    private const string Money
        = "readonly struct Money\n"
            + "{\n"
            + "    public long Cents { get; }\n"
            + "    public Money(long cents) => Cents = cents;\n"
            + "}\n";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-reorder-round-trip-")
            .FullName;

    static ReorderRoundTripFailureProcessTests()
        => RunConsole.Install();

    [Fact]
    public async Task A_Round_Trip_Failure_After_A_Reorder_Writes_The_Reorder_And_Exits_2()
    {
        File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        ".editorconfig"),
                "root = true\n");

        var path
            = Path
                .Combine(
                    _root,
                    "Money.cs");

        File
            .WriteAllText(
                path,
                Money);

        RoundTripCheck
            .ForcedFailureReasonForTesting
            .Value
            = ForcedReason;

        CliRun run;

        try
        {
            run
                = await RunAsync(
                    path);
        }
        finally
        {
            RoundTripCheck
                .ForcedFailureReasonForTesting
                .Value
                = null;
        }

        Assert
            .Equal(
                2,
                run
                    .ExitCode);

        Assert
            .Contains(
                $"error: {path}: round-trip check failed: {ForcedReason}; wrote the reorder output only, the file could not be formatted\n",
                run
                    .Error);

        Assert
            .DoesNotContain(
                "warning:",
                run
                    .Error);

        Assert
            .DoesNotContain(
                "formatted:",
                run
                    .Output);

        // The reorder landed (constructor above the property) and the layout did not (the
        // one-line members are as written).
        Assert
            .Equal(
                "readonly struct Money\n"
                    + "{\n"
                    + "    public Money(long cents) => Cents = cents;\n"
                    + "    public long Cents { get; }\n"
                    + "}\n",
                File
                    .ReadAllText(
                        path)
                    .TrimStart(
                        '\uFEFF'));

        // With the seam off the same file formats cleanly and then passes --check.
        Assert
            .Equal(
                0,
                (await RunAsync(
                    path))
                    .ExitCode);

        Assert
            .Equal(
                0,
                (await RunAsync(
                    path,
                    "--check"))
                    .ExitCode);
    }

    private static async Task<CliRun> RunAsync(
        string path,
        params string[] options)
    {
        StringWriter error
            = new();

        StringWriter output
            = new();

        int exitCode;

        using (RunConsole
            .Use(
                error,
                output))
        {
            exitCode
                = await Program
                    .RunInProcessAsync(
                        CommandLineOptions
                            .Parse(
                                [
                                    "--no-daemon",
                                    ..options,
                                    path
                                ]),
                        [
                            path
                        ]);
        }

        return new CliRun(
            error
                .ToString(),
            exitCode,
            output
                .ToString());
    }

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    private sealed record CliRun(
        string Error,
        int ExitCode,
        string Output);
}
