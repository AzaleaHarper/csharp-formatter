using System.Text.RegularExpressions;
using Csf.Cli;
using Csf.Domain;
using Csf.Razor;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// The Razor compiler makes the same page of a view before and after csf (spec § 13): for the
/// golden views and the spec's examples, without the rewrites, which change the C# and the
/// order of attributes on purpose.
/// </summary>
public sealed partial class ViewCompilerTests
{
    // The controls: the comparison sees each of these.
    [Theory]
    [InlineData(
        "<p><b>a</b><i>b</i></p>",
        "<p><b>a</b> <i>b</i></p>")]
    [InlineData(
        "<p><b>a</b> <i>b</i></p>",
        "<p><b>a</b><i>b</i></p>")]
    [InlineData(
        "<b>a</b>c",
        "<b>a</b> c")]
    [InlineData(
        "<b>a</b>",
        "<b> a</b>")]
    [InlineData(
        "<b>@foreach (var x in y) {<i>a</i>}</b>",
        "<b>@foreach (var x in y) { <i>a</i> }</b>")]
    [InlineData(
        "<p class=\"a\">b</p>",
        "<p class=\"c\">b</p>")]
    [InlineData(
        "<p class=\"@Model.A\">b</p>",
        "<p class=\"@Model.B\">b</p>")]
    [InlineData(
        "<p title=\"a\" class=\"b\">c</p>",
        "<p class=\"b\" title=\"a\">c</p>")]
    [InlineData(
        "<!-- a --><b>b</b>",
        "<b>b</b>")]
    [InlineData(
        "<textarea>a</textarea>",
        "<textarea>b</textarea>")]
    [InlineData(
        "@Model.A\n.B",
        "@Model.A.B")]
    [InlineData(
        "@if (a) { <b>b</b> }",
        "@if (c) { <b>b</b> }")]
    [InlineData(
        "@Model.A",
        "@Html.Raw(Model.A)")]
    public void AnotherPageCompilesToSomethingElse(
        string one,
        string other)
        => Assert.NotEqual(
            RazorCompiler.Output(one),
            RazorCompiler.Output(other));

    [Theory]
    [MemberData(nameof(Views))]
    public void TheFormattedViewCompilesToTheSamePage(
        string name)
    {
        var view
            = name.StartsWith(
                "spec ",
                StringComparison.Ordinal)
            ? Examples()
                .Single(
                    example => $"spec {example.Id}" == name)
                .Before
            : CliRun.StripBom(
                File.ReadAllText(
                    Path.Combine(
                        AppContext.BaseDirectory,
                        "Cases",
                        name,
                        "input.cshtml")));

        view
            = view.ReplaceLineEndings("\n");

        var formatted
            = ViewFormatter.Format(
                view,
                new ViewOptions(SortAttributes: false),
                valueNames => new ViewPieces(
                    CsfOptions.Default,
                    valueNames,
                    layoutOnly: true));

        Assert.NotNull(formatted.Text);

        Assert.Equal(
            RazorCompiler.Output(
                LastValueRegex()
                    .Replace(
                        view,
                        "${tag}\"${value}\"/>")),
            RazorCompiler.Output(formatted.Text));
    }

    // The one value csf writes quotes around: without them, right in front of the tag's end.
    [GeneratedRegex(
        """(?<tag><[\w-]+(\s+[\w-]+(="[^"]*")?)*\s+[\w-]+=)(?<value>[^\s"'<>]+)( />|(?<=<(br|hr|img|input|link)\s[^<>]*)>)""")]
    private static partial Regex LastValueRegex();

    // Brackets around a whole expression are free: what is written is the same value.
    [Theory]
    [InlineData(
        "<b>@Model.A.B.C</b>",
        "<b>@(Model\n  .A\n  .B\n  .C)</b>")]
    [InlineData(
        "@await Html.X.Y(\"a\")",
        "@(await Html\n  .X\n  .Y(\"a\"))")]
    [InlineData(
        "@Model.A?.B()?.C",
        "@(Model.A\n  ?.B()\n  ?.C)")]
    [InlineData(
        "<ul><li>a</li><li>b</li></ul>",
        "<ul>\n  <li>a</li>\n  <li>\n    b\n  </li>\n</ul>")]
    public void TwoViewsOfOnePageCompileToTheSame(
        string one,
        string other)
        => Assert.Equal(
            RazorCompiler.Output(one),
            RazorCompiler.Output(other));

    public static TheoryData<string> Views()
    {
        TheoryData<string> names
            = [];

        foreach (var input in Directory.GetFiles(
            Path.Combine(
                AppContext.BaseDirectory,
                "Cases"),
            "input.cshtml",
            SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal))
        {
            names.Add(
                Path.GetFileName(
                    Path.GetDirectoryName(input)!));
        }

        foreach (var example in Examples())
        {
            names.Add($"spec {example.Id}");
        }

        return names;
    }

    private static IEnumerable<SpecExample> Examples()
        => SpecExamples.Parse(
            File.ReadAllText(SpecExamples.BuiltDocumentPath))
            .Where(
                static example => example.Extension == ".cshtml");
}
