using Csf.Cli;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Discovers every directory under <c>Cases/</c> with an <c>input.cs</c> and an
/// <c>expected.cs</c>, formats <c>input.cs</c>, and asserts byte-equal with
/// <c>expected.cs</c>. The single primary spec encoder; new cases are added by anyone
/// who notices a formatter discrepancy and creates a folder.
/// </summary>
public class GoldenTestRunner
{
    public static IEnumerable<object[]> EnumerateCases()
    {
        var casesDir = Path.Combine(AppContext.BaseDirectory, "Cases");
        if (!Directory.Exists(casesDir))
        {
            yield break;
        }

        foreach (var dir in Directory.EnumerateDirectories(casesDir))
        {
            var input = Path.Combine(dir, "input.cs");
            var expected = Path.Combine(dir, "expected.cs");
            if (File.Exists(input) && File.Exists(expected))
            {
                yield return [Path.GetFileName(dir)];
            }
        }
    }

    [Theory]
    [MemberData(nameof(EnumerateCases))]
    public async Task FormatsToExpected(string caseName)
    {
        var caseDir = Path.Combine(AppContext.BaseDirectory, "Cases", caseName);
        var inputPath = Path.Combine(caseDir, "input.cs");
        var expectedPath = Path.Combine(caseDir, "expected.cs");

        // Copy input to a temp file so we don't mutate the test fixture.
        var tempPath = Path.Combine(Path.GetTempPath(), $"csf-golden-{Guid.NewGuid():N}.cs");
        File.Copy(inputPath, tempPath, overwrite: true);

        try
        {
            var runner = new FormatRunner();
            var result = await runner.FormatAsync(tempPath, checkOnly: false);

            Assert.True(
                result.Status != FormatStatus.Errored,
                $"format errored: {result.ErrorMessage}");

            // Read both with encoding awareness so the BOM doesn't cause spurious diffs.
            var actual = StripBom(await File.ReadAllTextAsync(tempPath));
            var expected = StripBom(await File.ReadAllTextAsync(expectedPath));

            Assert.Equal(expected, actual);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static string StripBom(string s)
        => s.StartsWith('﻿') ? s[1..] : s;
}
