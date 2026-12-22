using System.Text;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// The examples of <c>docs/formatting-spec.md</c> are tests: each before block is formatted
/// by the run <see cref="CliRun"/> makes (in a project when its fence says
/// <c>workspace</c>) and must come out as its after block, byte for byte but for the
/// trailing newline. One case per example, so a failure names the example.
/// </summary>
/// <remarks>
/// Regeneration: with <c>CSF_UPDATE_SPEC_EXAMPLES=1</c> a case whose after block differs
/// writes the formatter's output into the document instead of asserting, and then fails,
/// naming what it rewrote, so a run that regenerates never passes (CI cannot regenerate
/// unnoticed). A fence marked <c>manual</c> is not formatted here: xunit 2 has no skip at
/// run time, so such an example is left out of the cases, and the document says how it was
/// made.
/// </remarks>
public sealed class SpecExamplesTests
{
    private const string UpdateVariable
        = "CSF_UPDATE_SPEC_EXAMPLES";

    private static readonly Lock RewriteLock
        = new();

    [Theory]
    [MemberData(nameof(EnumerateExamples))]
    public async Task AfterBlockIsTheFormattedBeforeBlock(
        string id)
    {
        var example
            = SpecExamples.Parse(
                await File.ReadAllTextAsync(
                    SpecExamples.BuiltDocumentPath))
                .Single(
                    candidate => candidate.Id == id);

        var actual
            = WithoutTrailingNewlines(
                await CliRun.FormatTextAsync(
                    inProject: example.NeedsWorkspace,
                    source: $"{example.Before}\n"));

        var expected
            = WithoutTrailingNewlines(
                example.After);

        if (expected == actual)
        {
            return;
        }

        if (Environment.GetEnvironmentVariable(
            UpdateVariable)
            != "1")
        {
            Assert.Equal(
                expected,
                actual);

            return;
        }

        lock (RewriteLock)
        {
            // File.ReadAllText drops the spec's byte order mark and WriteAllText writes
            // none: the rewrite keeps it, so the diff shows only the after block.
            var path
                = SpecExamples.RepositoryDocumentPath;

            File.WriteAllText(
                path,
                SpecExamples.WithAfter(
                    actual,
                    File.ReadAllText(
                        path),
                    id),
                new UTF8Encoding(
                    encoderShouldEmitUTF8Identifier: File.ReadAllBytes(
                        path) is
                    [
                        0xEF,
                        0xBB,
                        0xBF,
                        ..,
                    ]));
        }

        Assert.Fail(
            $"rewrote the after block of example {id} in {SpecExamples.RepositoryDocumentPath}; review the change and run again without {UpdateVariable}");
    }

    private static string WithoutTrailingNewlines(
        string text)
        => text
            .TrimEnd(
                '\n');

    [Fact]
    public async Task DocumentPairsEveryExample()
    {
        var examples
            = SpecExamples.Parse(
                await File.ReadAllTextAsync(
                    SpecExamples.BuiltDocumentPath));

        Assert.NotEmpty(
            examples);
    }

    public static IEnumerable<object[]> EnumerateExamples()
    {
        if (!File.Exists(
            SpecExamples.BuiltDocumentPath))
        {
            yield break;
        }

        foreach (var example in SpecExamples.Parse(
            File.ReadAllText(
                SpecExamples.BuiltDocumentPath)))
        {
            if (!example.IsManual)
            {
                yield return
                    [
                        example.Id,
                    ];
            }
        }
    }
}
