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
/// The whole-set pre-passes — parameter reorder (<see cref="WholeSetParameterReorder"/>)
/// then member reorder (<see cref="WholeSetMemberReorder"/>) — run over the single case
/// file before the per-file pipeline — the same wiring the CLI uses in workspace mode —
/// so a case can exercise parameter / argument reordering and § 4.7 member ordering.
/// </remarks>
public class GoldenTestRunner
{
    public static IEnumerable<object[]> EnumerateCases()
    {
        var casesDir
            = Path
                .Combine(
                    AppContext.BaseDirectory,
                    "Cases");

        if (!Directory
            .Exists(
                casesDir))
        {
            yield break;
        }

        foreach (var dir in Directory
                .EnumerateDirectories(
                    casesDir))
        {
            var input
                = Path
                    .Combine(
                        dir,
                        "input.cs");

            var expected
                = Path
                    .Combine(
                        dir,
                        "expected.cs");

            if (File
                    .Exists(
                        input)
                && File
                    .Exists(
                        expected))
            {
                yield return [Path.GetFileName(dir)];
            }
        }
    }

    [Theory]
    [MemberData(nameof(EnumerateCases))]
    public async Task FormatsToExpected(
        string caseName)
    {
        var caseDir
            = Path
                .Combine(
                    AppContext.BaseDirectory,
                    "Cases",
                    caseName);

        var inputPath
            = Path
                .Combine(
                    caseDir,
                    "input.cs");

        var expectedPath
            = Path
                .Combine(
                    caseDir,
                    "expected.cs");

        // Copy input to a temp file so we don't mutate the test fixture.
        var tempPath
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-golden-{Guid.NewGuid():N}.cs");

        File
            .Copy(
                inputPath,
                tempPath,
                overwrite: true);

        try
        {
            FormatRunner formatRunner
                = new();

            var reorderedSource
                = RunReorderPrePass(
                    tempPath);

            var formatResult
                = await formatRunner
                    .FormatAsync(
                        checkOnly: false,
                        path: tempPath,
                        presuppliedSource: reorderedSource,
                        useWorkspace: true);

            Assert
                .True(
                    formatResult.Status != FormatStatus.Errored,
                    $"format errored: {formatResult
                        .ErrorMessage}");

            // Read both with encoding awareness so the BOM doesn't cause spurious diffs.
            var actual
                = StripBom(
                    await File
                        .ReadAllTextAsync(
                            tempPath));

            var expected
                = StripBom(
                    await File
                        .ReadAllTextAsync(
                            expectedPath));

            // Dev-only golden regeneration: `CSF_UPDATE_GOLDENS=1 dotnet test` rewrites each
            // expected.cs from the ACTUAL output of THIS exact path (reorder pre-pass + the
            // workspace pipeline), so a regenerated golden can never drift from what the test
            // asserts. The CLI alone cannot reproduce it — it does not run RunReorderPrePass.
            // No-op in CI (the variable is unset there).
            if (System
                .Environment
                .GetEnvironmentVariable(
                    "CSF_UPDATE_GOLDENS")
                == "1")
            {
                var repoExpectedPath
                    = Path
                        .GetFullPath(
                            Path
                                .Combine(
                                    AppContext.BaseDirectory,
                                    "..",
                                    "..",
                                    "..",
                                    "Cases",
                                    caseName,
                                    "expected.cs"));

                // Preserve the fixture's existing BOM presence so regeneration shows only real
                // content changes, never BOM churn (the harness strips the BOM before asserting
                // either way, so the fixtures are mixed; don't normalise them here).
                var hadBom
                    = (await File
                        .ReadAllBytesAsync(
                            repoExpectedPath)) is [
                        0xEF,
                        0xBB,
                        0xBF,
                        ..
                    ];

                var utf8Bytes
                    = System
                        .Text
                        .Encoding
                        .UTF8
                        .GetBytes(
                            actual);

                await File
                    .WriteAllBytesAsync(
                        repoExpectedPath,
                        hadBom
                            ? [
                                0xEF,
                                0xBB,
                                0xBF,
                                ..utf8Bytes
                            ]
                            : utf8Bytes);

                return;
            }

            Assert
                .Equal(
                    expected,
                    actual);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File
                    .Delete(
                        tempPath);
            }
        }
    }

    // Runs the whole-set pre-passes — parameter reorder then member reorder — over the
    // single case file, returning the rewritten text, or null when neither changed it.
    private static string? RunReorderPrePass(
        string path)
    {
        var source
            = File
                .ReadAllText(
                    path);

        var paramInput
            = new[]
            {
                new WholeSetParameterReorder.FileText(
                    path,
                    source)
            };

        var afterParams
            = WholeSetParameterReorder
                .Run(
                    paramInput)[0];

        var memberInput
            = new[]
            {
                new WholeSetMemberReorder.FileText(
                    path,
                    afterParams.Source),
            };

        var afterMembers
            = WholeSetMemberReorder
                .Run(
                    memberInput)[0];

        return afterMembers.Source != source
            ? afterMembers
                .Source
            : null;
    }

    private static string StripBom(
        string s)
        => s
            .StartsWith(
                '﻿')
            ? s[1..]
            : s;
}
