using Csf.Cli;
using Csf.Domain;
using Csf.Razor;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Views made by chance (<see cref="GeneratedViews"/>), compiled and run before and after csf,
/// rewrites and all: a browser shows the same page (spec § 13).
/// </summary>
public sealed class GeneratedViewTests
{
    private const int Count
        = 700;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AFormattedViewWritesTheSamePage(
        int seed)
    {
        GeneratedViews generated
            = new(seed);

        var views
            = Enumerable.Range(
                0,
                Count)
                .Select(_ => generated.Next())
                .ToList();

        var formatted
            = views
                .AsParallel()
                .AsOrdered()
                .Select(Format)
                .ToList();

        var before
            = ViewRun.Displayed(
                [
                    ..views.Select(ViewRun.AsMeant),
                ]);

        var after
            = ViewRun.Displayed(
                [
                    ..formatted.Select(
                        static view => ViewRun.AsMeant(
                            view.Text ?? "")),
                ]);

        var problems
            = before
                .Where(
                    view => formatted[view.Key].Text is null
                        || !after.TryGetValue(
                            view.Key,
                            out var pages)
                        || !pages.SequenceEqual(view.Value))
                .Select(
                    view => $"{formatted[view.Key].Message}\n{views[view.Key]}\n=====\n{formatted[view.Key].Text}")
                .ToList();

        Assert.True(
            problems.Count == 0,
            $"{problems.Count} views\n{problems.FirstOrDefault()}");

        // The rest is no valid C#: `<a href=/b/>c</a>` in a block of it, for one.
        Assert.True(
            before.Count
                > Count / 2,
            $"only {before.Count} views were run");

        Assert.True(
            formatted.Count(static view => view.Text is not null)
                - views
                    .Zip(formatted)
                    .Count(
                        static pair => pair.First
                            == pair
                                .Second
                                .Text)
                > Count / 2,
            "most views were left as they are");
    }

    // The controls: each is a page csf once made of the view beside it.
    [Theory]
    [InlineData(
        "<div data-@X=\"@X\">x</div>",
        "<div\n  data-\n  @X\n  =\"@X\">x</div>")]
    [InlineData(
        "<h@(i)>a</h@(i)>",
        "<h @(i)>a</h>@(i)>")]
    [InlineData(
        "<div @(X)@(X)>y</div>",
        "<div\n  @(X)\n  @(X)>y</div>")]
    [InlineData(
        "<p>\n  See <a href=\"/x\">it</a\n> now\n</p>",
        "<p>\n  See\n  <a href=\"/x\">it</a>\n  > now\n</p>")]
    [InlineData(
        "<b>x</b/>",
        "<b>x</b>\n/>")]
    [InlineData(
        "<b>x</b foo=\"1\">",
        "<b>x</b>\nfoo=\"1\">")]
    [InlineData(
        "@if (k)\n{\n  @:<pre>\n}\none   two\n</pre>",
        "@if (k)\n{\n  @:<pre>\n}\none two\n</pre>")]
    [InlineData(
        "<div>\n<textarea>\none   two\n</div>",
        "<div>\n  <textarea>\n  one two\n</div>")]
    [InlineData(
        "<span>\n@if (k)\n{\n<text>$</text>\n}\n@total\n</span>",
        "<span>\n  @if (k)\n  {\n    <text>$</text>\n  }\n  @total\n</span>")]
    [InlineData(
        "<b>1</b>\n@if (k)\n{\n    <text>plus</text>\n}\n  @total",
        "<b>1</b>\n@if (k)\n{\n  <text>plus</text>\n}\n@total")]
    [InlineData(
        "<b title=\"@(++i)\" id=\"@i\">x</b>",
        "<b\n  id=\"@i\"\n  title=\"@(++i)\">x</b>")]
    [InlineData(
        "<a href=/shop/>x</a>",
        "<a href=/shop />x</a>")]
    [InlineData(
        "<input value=@X/>",
        "<input value=@X />")]
    [InlineData(
        "<span>\n@{ WriteLiteral(\"$\");\n<b>5</b>\n}\n</span>",
        "<span>\n  @{\n    WriteLiteral(\"$\");\n\n    <b>5</b>\n  }\n</span>")]
    [InlineData(
        "<span>\n@{\nHtml.RenderPartial(\"a\");\n<b>5</b>\n}\n</span>",
        "<span>\n  @{\n    Html.RenderPartial(\"a\");\n\n    <b>5</b>\n  }\n</span>")]
    [InlineData(
        "A: *\n\nB:  @X",
        "A: * B: @X")]
    [InlineData(
        "<li>a < b\n@{ i++; }  \n</li foo=\"1\">",
        "<li>a < b\n\n@{\n  i++;\n}\n\n</li\nfoo=\"1\">")]
    [InlineData(
        "<input value=@E>",
        "<input value=@E />")]
    [InlineData(
        "<input value=@E />",
        "<input value=\"@E\"/>")]
    [InlineData(
        "<input value=@X />",
        "<input value=@X/>")]
    [InlineData(
        "<input value=a title=\"@N\" />",
        "<input value=a title=\"@N\"/>")]
    [InlineData(
        "<input value=@E disabled />",
        "<input value=@E disabled/>")]
    [InlineData(
        "<input value=@E id=\"b\" />",
        "<input value=@E id=\"b\"/>")]
    [InlineData(
        "<input @(a ? \"value=5\" : \"\") />",
        "<input @(a ? \"value=5\" : \"\")/>")]
    [InlineData(
        "<input value=@E class=\"a\">",
        "<input\n  class=\"a\"\n  value=@E>")]
    [InlineData(
        "<a href=@E class=\"b\">1</a>",
        "<a\n  class=\"b\"\n  href=@E>1</a>")]
    [InlineData(
        "<option>\n  a\n</option>",
        "<option>a</option>")]
    [InlineData(
        "<option>@X @X</option>",
        "<option>\n  @X @X\n</option>")]
    [InlineData(
        "See <https://a.example/b>\n  or  <name@@host.example>\nList<string>",
        "See <https://a.example/b> or <name@@host.example> List<string>")]
    [InlineData(
        "<div style=\"white-space: pre\">a\n  b</div>",
        "<div style=\"white-space: pre\">\n  a b\n</div>")]
    [InlineData(
        "<p style=\"color: red; white-space: pre-line\">a\n<b>b</b></p>",
        "<p style=\"color: red; white-space: pre-line\">a <b>b</b></p>")]
    [InlineData(
        "<p style=\"@S\">a\nb</p>",
        "<p style=\"@S\">\n  a b\n</p>")]
    [InlineData(
        "<div xml:space=\"preserve\">a  b</div>",
        "<div xml:space=\"preserve\">a b</div>")]
    [InlineData(
        "<?xml version=\"1.0\"?>\n<rss><link>a</link><p>b</p></rss>",
        "<?xml version=\"1.0\"?>\n<rss>\n<link />a</link>\n\n<p>b</p></rss>")]
    [InlineData(
        "a<div hidden>1</div>b",
        "a\n<div hidden>1</div>\nb")]
    [InlineData(
        "a<div style=\"float: left\">1</div>b",
        "a\n<div style=\"float: left\">1</div>\nb")]
    [InlineData(
        "<div style='display: inline'><b>1</b>2</div>",
        "<div style='display: inline'>\n  <b>1</b>2\n</div>")]
    [InlineData(
        "a<dialog>1</dialog>b",
        "a\n<dialog>1</dialog>\nb")]
    public void APageThatIsNotTheSameIsSeen(
        string view,
        string wrong)
    {
        var pages
            = ViewRun.Displayed(
                [
                    view,
                    wrong,
                    ViewRun.AsMeant(view),
                    ViewRun.AsMeant(
                        Format(view).Text!),
                ]);

        Assert.False(
            pages[0].SequenceEqual(pages[1]));

        Assert.Equal(
            pages[2],
            pages[3]);
    }

    private static FormattedView Format(
        string view)
        => ViewFormatter.Format(
            view,
            new ViewOptions(),
            static valueNames => new ViewPieces(
                CsfOptions.Default,
                valueNames));
}
