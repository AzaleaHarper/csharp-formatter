using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Discovers every directory under <c>Cases/</c> with an <c>input.cs</c> or <c>input.cshtml</c>,
/// formats it, and asserts byte-equal with the <c>expected</c> file beside it. A case without one fails.
/// </summary>
/// <remarks>
/// Each case is formatted by the CLI's own in-process run (<see cref="CliRun"/>). A case
/// folder with a <c>Case.csproj</c> is formatted inside that project, so it can exercise
/// parameter / argument reordering, § 7 member ordering and the rules a sound workspace
/// gates; a case without one is formatted as a file in no project is.
/// </remarks>
public class GoldenTestRunner
{
    public static IEnumerable<object[]> EnumerateCases()
    {
        var casesDir
            = Path.Combine(
                AppContext.BaseDirectory,
                "Cases");

        if (!Directory.Exists(casesDir))
        {
            yield break;
        }

        foreach (var dir in Directory.EnumerateDirectories(casesDir))
        {
            if (File.Exists(
                Path.Combine(
                    dir,
                    "input.cs"))
                || File.Exists(
                    Path.Combine(
                        dir,
                        "input.cshtml")))
            {
                yield return
                    [
                        Path.GetFileName(dir),
                    ];
            }
        }
    }

    /// <summary>
    /// What a case's files are called behind <c>input</c> and <c>expected</c>: <c>.cshtml</c>
    /// for a view, else <c>.cs</c>.
    /// </summary>
    public static string ExtensionOf(
        string caseDir)
        => File.Exists(
            Path.Combine(
                caseDir,
                "input.cshtml"))
        ? ".cshtml"
        : ".cs";

    [Theory]
    [MemberData(nameof(EnumerateCases))]
    public async Task FormatsToExpected(
        string caseName)
    {
        var caseDir
            = Path.Combine(
                AppContext.BaseDirectory,
                "Cases",
                caseName);

        var extension
            = ExtensionOf(caseDir);

        var inputPath
            = Path.Combine(
                caseDir,
                $"input{extension}");

        var expectedPath
            = Path.Combine(
                caseDir,
                $"expected{extension}");

        var actual
            = await CliRun.FormatAsync(
                caseDir,
                inputPath);

        // Dev-only golden regeneration: `CSF_UPDATE_GOLDENS=1 dotnet test` rewrites each
        // expected.cs from the ACTUAL output of the CLI's run (CliRun), so a regenerated
        // golden can never drift from what the test asserts. No-op in CI (the variable is
        // unset there).
        if (System.Environment.GetEnvironmentVariable("CSF_UPDATE_GOLDENS")
            == "1")
        {
            var repoExpectedPath
                = Path.GetFullPath(
                    Path.Combine(
                        AppContext.BaseDirectory,
                        "..",
                        "..",
                        "..",
                        "Cases",
                        caseName,
                        $"expected{extension}"));

            // Preserve the fixture's existing BOM presence so regeneration shows only real
            // content changes, never BOM churn (the harness strips the BOM before asserting
            // either way, so the fixtures are mixed; don't normalise them here).
            var hadBom
                = !File.Exists(repoExpectedPath)
                || (await File.ReadAllBytesAsync(repoExpectedPath)) is
                [
                    0xEF,
                    0xBB,
                    0xBF,
                    ..,
                ];

            var utf8Bytes
                = System.Text.Encoding.UTF8
                    .GetBytes(actual);

            await File.WriteAllBytesAsync(
                repoExpectedPath,
                hadBom
                    ? [
                        0xEF,
                        0xBB,
                        0xBF,
                        ..utf8Bytes,
                    ]
                    : utf8Bytes);

            return;
        }

        Assert.True(
            File.Exists(expectedPath),
            $"{caseName} has no expected{extension}: CSF_UPDATE_GOLDENS=1 writes it");

        // Read with encoding awareness so the BOM doesn't cause spurious diffs.
        var expected
            = CliRun.StripBom(
                await File.ReadAllTextAsync(expectedPath));

        Assert.Equal(
            expected,
            actual);
    }
}
