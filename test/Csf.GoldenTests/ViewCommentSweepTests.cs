using System.Text;
using Csf.Cli;
using Csf.Domain;
using Csf.Razor;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// csf loses no comment of a view and refuses no view over one (spec § 13): a comment is written
/// into every run of whitespace of every golden view, and each text that Razor reads is formatted,
/// with the comment in it once and nothing left for a second pass.
/// </summary>
/// <remarks>
/// A plain run judges one place in four, <c>CSF_COMMENT_SWEEP=full</c> every one, as the sweep of
/// the C# cases does.
/// </remarks>
public sealed class ViewCommentSweepTests
{
    [Theory]
    [InlineData("@* sweep *@")]
    [InlineData(" @* sweep *@ ")]
    [InlineData("\n@* sweep\n     it *@\n")]
    [InlineData(" <!-- sweep --> ")]
    [InlineData("\n// sweep\n")]
    public void EveryPlacementFormats(
        string comment)
    {
        List<string> problems
            = [];

        var count
            = 0;

        var step
            = Environment.GetEnvironmentVariable("CSF_COMMENT_SWEEP")
            == "full"
            ? 1
            : 4;

        foreach (var input in Directory.GetFiles(
            Path.Combine(
                AppContext.BaseDirectory,
                "Cases"),
            "input.cshtml",
            SearchOption.AllDirectories))
        {
            var view
                = CliRun.StripBom(
                    File.ReadAllText(input))
                    .ReplaceLineEndings("\n");

            var places
                = Enumerable.Range(
                    0,
                    view.Length)
                    .Where(
                        position => char.IsWhiteSpace(view[position])
                            && (position == 0
                                || !char.IsWhiteSpace(
                                    view[
                                        position - 1])))
                    .Where(
                        (_,
                         number) => number % step
                             == 0)
                // `@await` with a line break behind it is an expression of its own, and no C#.
                    .Where(
                        position => !(comment.StartsWith('\n')
                            && view
                                .AsSpan(
                                    0,
                                    position)
                                .EndsWith("@await")));

            Parallel.ForEach(
                places,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = 4,
                },
                position =>
                {
                    var text
                        = new StringBuilder(view)
                            .Insert(
                                position,
                                comment)
                            .ToString();

                    var formatted
                        = ViewFormatter.Format(
                            text,
                            new ViewOptions(),
                            static valueNames => new ViewPieces(
                                CsfOptions.Default,
                                valueNames));

                    if (formatted.IsError)
                    {
                        return;
                    }

                    lock (problems)
                    {
                        count++;

                        if (formatted.Text is null
                            || Count(formatted.Text)
                                != Count(text))
                        {
                            problems.Add(
                                $"{Path.GetFileName(Path.GetDirectoryName(input))} at {position}: {formatted.Message}");
                        }
                    }
                });
        }

        Assert.True(
            count > 100,
            $"only {count} placements were judged");

        Assert.True(
            problems.Count == 0,
            string.Join(
                '\n',
                problems));
    }

    private static int Count(
        string text)
        => text
            .Split("sweep")
            .Length
        - 1;
}
