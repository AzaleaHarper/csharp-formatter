using Csf.Cli;
using Csf.Workspace;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Idempotency guard: a formatter MUST satisfy <c>format(format(x)) == format(x)</c> —
/// formatting an already-formatted file is a no-op. Every <c>expected.cs</c> under
/// <c>Cases/</c> IS canonical formatter output, so feeding it back through the exact
/// same pipeline <see cref="GoldenTestRunner"/> uses must reproduce it byte-for-byte.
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
            = await FormatThroughHarnessAsync(
                expectedPath,
                canonical);

        Assert
            .Equal(
                canonical,
                formatted);
    }

    private static string StripBom(
        string s)
        => s
            .StartsWith(
                '﻿')
            ? s[1..]
            : s;

    /// <summary>
    /// Formats <paramref name="source"/> through the same path <see cref="GoldenTestRunner"/>
    /// uses — whole-set parameter / member reorder pre-pass, then the per-file pipeline
    /// in workspace mode — and returns the rendered text.
    /// </summary>
    private static async Task<string> FormatThroughHarnessAsync(
        string path,
        string source)
    {
        var tempPath
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-idem-{Guid.NewGuid():N}.cs");

        await File
            .WriteAllTextAsync(
                tempPath,
                source);

        try
        {
            var reorderedSource
                = RunReorderPrePass(
                    tempPath,
                    source);

            var formatResult
                = await new FormatRunner()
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

            return StripBom(
                await File
                    .ReadAllTextAsync(
                        tempPath));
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
    // single file, returning the rewritten text, or null when neither changed it.
    private static string? RunReorderPrePass(
        string path,
        string source)
    {
        var afterParams
            = WholeSetParameterReorder
                .Run(
                    [
                        new WholeSetParameterReorder.FileText(
                            path,
                            source)
                    ])[0];

        var afterMembers
            = WholeSetMemberReorder
                .Run(
                    [
                        new WholeSetMemberReorder.FileText(
                            path,
                            afterParams.Source)
                    ])[0];

        return afterMembers.Source != source
            ? afterMembers
                .Source
            : null;
    }
}
