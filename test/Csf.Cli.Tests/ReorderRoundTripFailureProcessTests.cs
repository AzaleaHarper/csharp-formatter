using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A file the reorder pre-pass rewrote and the reformat then failed on (the round-trip
/// token-count guard) keeps the reorder — a declaration's reorder must land together with
/// its call sites in other files — but the run must not exit 0: the file is not formatted,
/// and a <c>--check</c> on it fails. Before this the run printed a warning, reported the
/// file as formatted and exited 0, hiding the failure from CI and hooks.
/// </summary>
public sealed class ReorderRoundTripFailureProcessTests
    : IDisposable
{
    // The layout drops the `checked` token of `operator checked +`, so the reformat fails
    // the round-trip guard; the constructor below the property gives the member reorder
    // something to move, so the pre-pass rewrites the file first. Once the checked-operator
    // layout is fixed this input formats cleanly and the test needs another construct the
    // formatter mishandles.
    private const string Money
        = "readonly struct Money\n"
            + "{\n"
            + "    public long Cents { get; }\n"
            + "    public Money(long cents) => Cents = cents;\n"
            + "    public static Money operator +(Money left, Money "
            + "right) => new Money(left.Cents + right.Cents);\n"
            + "    public static Money operator checked +(Money left, Money "
            + "right) => new Money(checked(left.Cents + right.Cents));\n"
            + "}\n";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-reorder-round-trip-")
            .FullName;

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

        var run
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "--no-daemon",
                        "Money.cs"
                    ],
                    Path
                        .Combine(
                            _root,
                            "runtime"));

        Assert
            .Equal(
                2,
                run.ExitCode);

        Assert
            .Contains(
                "error: <copy>/Money.cs: round-trip check failed: token count changed: 78 → 77; wrote the reorder output only, the file could not be formatted",
                run.StandardError);

        Assert
            .DoesNotContain(
                "warning:",
                run.StandardError);

        Assert
            .DoesNotContain(
                "formatted:",
                run.StandardOutput);

        var written
            = File
                .ReadAllText(
                    path);

        // The reorder landed (constructor above the property) and the layout did not (the
        // one-line members are as written, and the `checked` operator is intact).
        Assert
            .True(
                written
                    .IndexOf(
                        "public Money(long cents)",
                        StringComparison.Ordinal)
                    < written
                        .IndexOf(
                            "public long Cents",
                            StringComparison.Ordinal),
                written);

        Assert
            .Contains(
                "    public static Money operator checked +(Money left, Money right) => new Money(checked(left.Cents + right.Cents));\n",
                written);

        var check
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "--no-daemon",
                        "--check",
                        "Money.cs"
                    ],
                    Path
                        .Combine(
                            _root,
                            "runtime"));

        Assert
            .Equal(
                2,
                check.ExitCode);

        Assert
            .Contains(
                "error: <copy>/Money.cs: round-trip check failed: token count changed: 78 → 77\n",
                check.StandardError);
    }

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);
}
