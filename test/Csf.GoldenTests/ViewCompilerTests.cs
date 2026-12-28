using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// What the Razor compiler makes of two views that csf takes for the same page, and of two that
/// it does not.
/// </summary>
public sealed class ViewCompilerTests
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
}
