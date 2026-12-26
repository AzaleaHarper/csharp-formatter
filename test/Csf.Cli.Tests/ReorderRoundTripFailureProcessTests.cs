using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A file whose members the pre-pass would put in csf's order and whose reformat then fails
/// (the round-trip guard) is left exactly as it is: a member reorder touches no other file,
/// so nothing depends on it (what a refused file gets when the cross-file parameter reorder
/// changed it is in <see cref="RefusedFileStaysInStepTests"/>). The run must not exit 0: the
/// file is not formatted, and a <c>--check</c> on it fails, so CI and hooks see the failure.
/// The failure is forced through <see cref="RoundTripCheck.ForcedFailureReasonForTesting"/>;
/// the input is a plain struct whose constructor the member reorder would move above the
/// property.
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
        = Directory.CreateTempSubdirectory("csf-reorder-round-trip-")
            .FullName;

    static ReorderRoundTripFailureProcessTests()
        => RunConsole.Install();

    [Fact]
    public async Task A_Round_Trip_Failure_Leaves_The_File_As_It_Was_And_Exits_2()
    {
        File.WriteAllText(
            Path.Combine(
                _root,
                ".editorconfig"),
            "root = true\n");

        var path
            = Path.Combine(
                _root,
                "Money.cs");

        File.WriteAllText(
            path,
            Money);

        RoundTripCheck.ForcedFailureReasonForTesting
            .Value
            = ForcedReason;

        CliRun run;

        try
        {
            run
                = await RunAsync(path);
        }
        finally
        {
            RoundTripCheck.ForcedFailureReasonForTesting
                .Value
                = null;
        }

        Assert.Equal(
            2,
            run.ExitCode);

        Assert.Contains(
            $"error: {path}: round-trip check failed: {ForcedReason}; file left as it is\n",
            run.Error);

        Assert.DoesNotContain(
            "warning:",
            run.Error);

        Assert.DoesNotContain(
            "formatted:",
            run.Output);

        // Nothing landed: not the member order (the constructor is still below the property),
        // not the layout, not a byte order mark.
        Assert.Equal(
            Encoding.UTF8
                .GetBytes(Money),
            File.ReadAllBytes(path));

        // With the seam off the same file formats cleanly and then passes --check.
        Assert.Equal(
            0,
            (await RunAsync(path)).ExitCode);

        Assert.Equal(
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
            = new()
            {
                NewLine = "\n",
            };

        StringWriter output
            = new()
            {
                NewLine = "\n",
            };

        int exitCode;

        using (RunConsole.Use(
            error,
            output))
        {
            exitCode
                = await Program.RunInProcessAsync(
                    CommandLineOptions.Parse(
                        [
                            "--no-daemon",
                            ..options,
                            path,
                        ]),
                    [
                        path,
                    ]);
        }

        return new CliRun(
            error.ToString(),
            exitCode,
            output.ToString());
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    private sealed record CliRun(
        string Error,
        int ExitCode,
        string Output);
}
