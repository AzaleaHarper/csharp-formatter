using Csf.Cli;
using Csf.Workspace;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Discovers every directory under <c>Cases/</c> with an <c>input.cs</c> and an
/// <c>expected.cs</c>, formats <c>input.cs</c>, and asserts byte-equal with
/// <c>expected.cs</c>. The single primary spec encoder; new cases are added by anyone
/// who notices a formatter discrepancy and creates a folder.
/// </summary>
/// <remarks>
/// The whole-set parameter-reorder pre-pass (<see cref="WholeSetParameterReorder"/>) runs
/// over the single case file before the per-file pipeline — the same wiring the CLI uses
/// in workspace mode — so a case can exercise parameter / argument reordering.
/// </remarks>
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
            string? reorderedSource = RunReorderPrePass(tempPath);
            var result = await runner.FormatAsync(
                tempPath, checkOnly: false, useWorkspace: true, presuppliedSource: reorderedSource);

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

    // Runs the whole-set parameter-reorder pre-pass over the single case file and
    // returns its rewritten text, or null when the pre-pass left the file unchanged.
    private static string? RunReorderPrePass(string path)
    {
        string source = File.ReadAllText(path);
        var input = new[] { new WholeSetParameterReorder.FileText(path, source) };
        WholeSetParameterReorder.FileText rewritten = WholeSetParameterReorder.Run(input)[0];
        return rewritten.Changed ? rewritten.Source : null;
    }

    private static string StripBom(string s)
        => s.StartsWith('﻿') ? s[1..] : s;
}
