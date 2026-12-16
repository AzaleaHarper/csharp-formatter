using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Idempotency guard: a formatter MUST satisfy <c>format(format(x)) == format(x)</c> —
/// formatting an already-formatted file is a no-op. Every <c>expected.cs</c> under
/// <c>Cases/</c> IS canonical formatter output, so feeding it back through the same CLI
/// run <see cref="GoldenTestRunner"/> uses (<see cref="CliRun"/>) must reproduce it
/// byte-for-byte.
/// A failure here means a single CLI run (or the pre-commit hook) can leave a file
/// that <c>--check</c> then rejects.
/// </summary>
public sealed class GoldenIdempotencyTests
{
    public static IEnumerable<object[]> EnumerateCases()
        => GoldenTestRunner.EnumerateCases();

    [Theory]
    [MemberData(nameof(EnumerateCases))]
    public async Task FormattingExpectedIsANoOp(
        string caseName)
    {
        var expectedPath
            = Path
                .Combine(
                    AppContext.BaseDirectory,
                    "Cases",
                    caseName,
                    "expected.cs");

        var canonical
            = StripBom(
                await File
                    .ReadAllTextAsync(
                        expectedPath));

        var formatted
            = await CliRun
                .FormatAsync(
                    Path
                        .Combine(
                            AppContext.BaseDirectory,
                            "Cases",
                            caseName),
                    expectedPath);

        Assert
            .Equal(
                canonical,
                formatted);
    }

    private static string StripBom(
        string s)
        => CliRun
            .StripBom(
                s);
}
