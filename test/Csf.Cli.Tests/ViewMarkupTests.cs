using Csf.Razor;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The layout of markup (spec § 13), rule by rule: where a rule applies, and next to it where
/// it does not. Every result is also formatted again, as each run of csf does.
/// </summary>
public sealed class ViewMarkupTests
{
    // 80 columns with the tag around it, and 81.
    private const string Fits
        = "A run of text that ends in the last column that csf writes, not one more.";

    [Theory]
    [InlineData(
        "<p>1</p>\n\n\n<p>2</p>",
        "<p>1</p>\n<p>2</p>")]
    [InlineData(
        "<p>1</p>\n<p> 2 </p>\n<p>3</p>",
        "<p>1</p>\n\n<p>\n  2\n</p>\n\n<p>3</p>")]
    [InlineData(
        "<div>\n\n<p>1</p>\n\n</div>",
        "<div>\n  <p>1</p>\n</div>")]
    [InlineData(
        "1\n\n<b> 2 </b>\n\n3",
        "1\n<b>\n  2\n</b>\n3")]
    [InlineData(
        "<!-- a -->\n\n<p> 1 </p>",
        "<!-- a -->\n<p>\n  1\n</p>")]
    [InlineData(
        "<p>1</p>\n<!-- a -->\n<p> 2 </p>",
        "<p>1</p>\n\n<!-- a -->\n<p>\n  2\n</p>")]
    [InlineData(
        "<p>1</p> <!-- a -->\n<p>2</p>",
        "<p>1</p> <!-- a -->\n<p>2</p>")]
    [InlineData(
        "<!-- a -->",
        "<!-- a -->")]
    public void BlankLinesAndComments(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    // What other formatters of Razor files have been seen to change.
    [Theory]
    [InlineData(
        "<div>\n<pre>\n  1\n    2\n</pre>\n</div>",
        "<div>\n  <pre>\n  1\n    2\n</pre>\n</div>")]
    [InlineData(
        "<div>\n<textarea>\n1\n  2</textarea>\n</div>",
        "<div>\n  <textarea>\n1\n  2</textarea>\n</div>")]
    [InlineData(
        "<div>\n<b title=\"1\n2\n   3\">4</b>\n</div>",
        "<div>\n  <b title=\"1\n2\n   3\">4</b>\n</div>")]
    [InlineData(
        "<b>1</b><b>2</b><span>\n3\n</span>",
        "<b>1</b><b>2</b><span>\n  3\n</span>")]
    [InlineData(
        "<div>\n<script>\nif (a) {\n b();\n}\n</script>\n</div>",
        "<div>\n  <script>\nif (a) {\n b();\n}\n</script>\n</div>")]
    [InlineData(
        "<pre><div><p>1</p></div></pre>",
        "<pre><div><p>1</p></div></pre>")]
    // What an element says of itself: its own style, an option without a value.
    [InlineData(
        "<div>\n<p style=\"white-space: pre-line\">1\n2  3 <b>4</b>\n</p>\n</div>",
        "<div>\n  <p style=\"white-space: pre-line\">1\n2  3 <b>4</b>\n</p>\n</div>")]
    [InlineData(
        "<div style=\"@Model.Style\">1  2</div>",
        "<div style=\"@Model.Style\">1  2</div>")]
    [InlineData(
        "<div style=\"width: @Model.W\">1  2</div>",
        "<div style=\"width: @Model.W\">1 2</div>")]
    [InlineData(
        "<div style=\"@(a ? \"width: 1%\" : \"\")\">1  2</div>",
        "<div style=\"@(a ? \"width: 1%\" : \"\")\">1 2</div>")]
    [InlineData(
        "<div xml:space=\"preserve\">1  2</div>",
        "<div xml:space=\"preserve\">1  2</div>")]
    [InlineData(
        "<select><option> 1  2 </option><option value=\"3\">3  4</option></select>",
        "<select>\n  <option> 1  2 </option>\n  <option value=\"3\">3 4</option>\n</select>")]
    [InlineData(
        "<p>1</p>\n<div>\n@Html.Raw(\"<pre>\")\n1  2\n@Html.Raw(\"</pre>\")\n</div>",
        "<p>1</p>\n\n<div>\n  @Html.Raw(\"<pre>\")\n1  2\n@Html.Raw(\"</pre>\")\n</div>")]
    [InlineData(
        "<div contenteditable=\"plaintext-only\"> 1   <b>2</b></div>",
        "<div contenteditable=\"plaintext-only\"> 1   <b>2</b></div>")]
    [InlineData(
        "<div contenteditable=\"true\"> 1   <b>2</b></div>",
        "<div contenteditable=\"true\">\n  1 <b>2</b>\n</div>")]
    [InlineData(
        "<p style=\"-webkit-user-modify: read-write-plaintext-only\"> 1   2</p>",
        "<p style=\"-webkit-user-modify: read-write-plaintext-only\"> 1   2</p>")]
    [InlineData(
        "1<table style=\"display: inline\"><tr><td>2</td></tr></table>3",
        "1<table style=\"display: inline\"><tr><td>2</td></tr></table>3")]
    [InlineData(
        "<title>a<br>b</title>",
        "<title>a<br>b</title>")]
    public void ContentThatIsKept(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    [Theory]
    [InlineData(
        "<div>\n    @functions { int A => 1; }\n</div>",
        "<div>\n  @functions\n  {\n    int A => 1 ;\n  }\n</div>")]
    [InlineData(
        "<div>\n    @section A { <b>1</b> }\n</div>",
        "<div>\n  @section A\n  {\n    <b>1</b>\n  }\n</div>")]
    [InlineData(
        "<div>\n    @inject A B\n  1</div>",
        "<div>\n  @inject A B\n  1\n</div>")]
    public void DirectivesInAnElement(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    [Theory]
    // A block element opens around an element, or where it does not fit; text alone stays.
    [InlineData(
        "<p>1</p>",
        "<p>1</p>")]
    [InlineData(
        "<p> 1 </p>",
        "<p>\n  1\n</p>")]
    [InlineData(
        "<p></p>",
        "<p></p>")]
    [InlineData(
        "<p><b>1</b></p>",
        "<p>\n  <b>1</b>\n</p>")]
    [InlineData(
        "<div>1<p>2</p>3</div>",
        "<div>\n  1\n  <p>2</p>\n  3\n</div>")]
    [InlineData(
        $"<p>{Fits}</p>",
        $"<p>{Fits}</p>")]
    [InlineData(
        $"<p>{Fits}!</p>",
        $"<p>\n  {Fits}!\n</p>")]
    // Any other keeps what is glued to its tags.
    [InlineData(
        "<span><b>1</b></span>",
        "<span><b>1</b></span>")]
    [InlineData(
        "<span> <b>1</b> </span>",
        "<span>\n  <b>1</b>\n</span>")]
    [InlineData(
        "<my-tag><p>1</p></my-tag>",
        "<my-tag>\n  <p>1</p>\n</my-tag>")]
    [InlineData(
        "<b>1</b><i>2</i>",
        "<b>1</b><i>2</i>")]
    [InlineData(
        "<b>1</b> <i>2</i>",
        "<b>1</b>\n<i>2</i>")]
    [InlineData(
        "<b>1</b>% <i>2</i>",
        "<b>1</b>%\n<i>2</i>")]
    // Text and one simple element are a pair; three parts take a line each.
    [InlineData(
        "1 <b>2</b>",
        "1 <b>2</b>")]
    [InlineData(
        "1\n<b>2</b>",
        "1 <b>2</b>")]
    [InlineData(
        "1 <b a=\"1\" b=\"2\">2</b>",
        "1\n<b\n  a=\"1\"\n  b=\"2\">2</b>")]
    [InlineData(
        "1 <b><i>2</i></b>",
        "1\n<b><i>2</i></b>")]
    [InlineData(
        "1 <b>2</b> 3",
        "1\n<b>2</b>\n3")]
    [InlineData(
        "1 2\n3   4\n<p>5</p>",
        "1 2 3 4\n<p>5</p>")]
    public void ElementsAndText(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    /// <summary>A browser drops a line break beside a zero width space, and shows a space.</summary>
    [Theory]
    [InlineData(
        "<p>a<wbr> b <b>c</b></p>",
        "<p>\n  a<wbr> b\n  <b>c</b>\n</p>")]
    [InlineData(
        "<p>a &#8203; <b>c</b></p>",
        "<p>\n  a &#8203; <b>c</b>\n</p>")]
    [InlineData(
        "<p>a &ZeroWidthSpace; @b &#x200B;\n<b>c</b></p>",
        "<p>\n  a &ZeroWidthSpace; @b &#x200B;\n<b>c</b>\n</p>")]
    public void GapsBesideAZeroWidthSpaceStay(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    /// <summary>
    /// Vue drops a gap between two elements when there is a line break in it, and shows it when
    /// there is none.
    /// </summary>
    [Theory]
    [InlineData(
        "<p>{{ a }}</p><b>1</b> <i>2</i>\n<b>3</b>",
        "<p>{{ a }}</p>\n<b>1</b> <i>2</i>\n<b>3</b>")]
    [InlineData(
        "<b v-if=\"a\">1</b> <i>2</i>",
        "<b v-if=\"a\">1</b> <i>2</i>")]
    [InlineData(
        "<b :title=\"a\">1</b> <i>2</i>",
        "<b :title=\"a\">1</b> <i>2</i>")]
    [InlineData(
        "<b @@click=\"a\">1</b> <i>2</i>",
        "<b @@click=\"a\">1</b> <i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> @* c *@ <i>2</i>",
        "<b v-if=\"a\">1</b> @* c *@ <i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> @Html.Partial(\"b\") <i>2</i>",
        "<b v-if=\"a\">1</b> @Html.Partial(\"b\") <i>2</i>")]
    // Beside a block element, a `<br>` and text it makes no difference.
    [InlineData(
        "<b v-if=\"a\">1</b> <p>2</p> <i>3</i>",
        "<b v-if=\"a\">1</b>\n<p>2</p>\n<i>3</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> <br> <i>3</i> a <i>4</i>",
        "<b v-if=\"a\">1</b>\n<br/>\n<i>3</i>\na\n<i>4</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b>@if (a) { <i>2</i> }<b>3</b>",
        "<b v-if=\"a\">1</b>@if (a) { <i>2</i> }<b>3</b>")]
    [InlineData(
        "@foreach (var a in b) { <i v-if=\"a\">2</i> }",
        "@foreach (var a in b) { <i v-if=\"a\">2</i> }")]
    // Without a sign of Vue.
    [InlineData(
        "<b>1</b> <i>2</i>",
        "<b>1</b>\n<i>2</i>")]
    [InlineData(
        "<b title=\":a\">1</b> <i>2</i>",
        "<b title=\":a\">1</b>\n<i>2</i>")]
    public void GapsThatVueDropsStayOnTheirLine(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    /// <summary>A script reads what stands between the braces as code.</summary>
    [Theory]
    [InlineData(
        "<p>{{ a ? 'We are open until the end of the week, each day from eight to six' : 'b  c' }}   d</p>",
        "<p>\n  {{ a ? 'We are open until the end of the week, each day from eight to six' : 'b  c' }}\n  d\n</p>")]
    [InlineData(
        "<p>x{{ a\n     | upper }}y   z</p>",
        "<p>\n  x{{ a\n     | upper }}y z\n</p>")]
    [InlineData(
        "<p>{{ @Model.Name   + 'a  b' }}  c</p>",
        "<p>{{ @Model.Name   + 'a  b' }} c</p>")]
    [InlineData(
        "<p>{{ a   <b>b   c</b> }}  c</p>",
        "<p>{{ a   <b>b   c</b> }} c</p>")]
    [InlineData(
        "<p>{{ a   <b>b   }}   c</b> d   e</p>",
        "<p>{{ a   <b>b   }}   c</b> d e</p>")]
    [InlineData(
        "<p>{{a}}  {{'b  c'}}{{  d }}</p>",
        "<p>{{a}} {{'b  c'}}{{  d }}</p>")]
    // One that is not closed beside it is text.
    [InlineData(
        "<p>{{ a   b</p><p>c   }}</p>",
        "<p>{{ a b</p>\n<p>c }}</p>")]
    [InlineData(
        "<p>{{ a   b</p><script>c(  {d:{}})</script>",
        "<p>{{ a b</p>\n<script>c(  {d:{}})</script>")]
    public void InterpolationsAreKeptWhole(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    [Theory]
    [InlineData(
        "<li>1\n<li>2",
        "<li>1\n<li>2")]
    [InlineData(
        "</div>\n<p>1</p>",
        "</div>\n<p>1</p>")]
    [InlineData(
        "<!DOCTYPE html>\n<html><head><title>1</title></head><body></body></html>",
        "<!DOCTYPE html>\n\n<html>\n  <head>\n    <title>1</title>\n  </head>\n\n  <body></body>\n</html>")]
    [InlineData(
        "<svg><path d=\"M0\n 0\" /></svg>",
        "<svg><path d=\"M0\n 0\"/></svg>")]
    [InlineData(
        "1&nbsp;2 &amp; 3 @@ 4",
        "1&nbsp;2 &amp; 3 @@ 4")]
    public void MarkupThatIsNoTree(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    // C# in a name, and end tags with something in them: what is glued stays so.
    [Theory]
    [InlineData(
        "<b data-@key=\"@value\">1</b>",
        "<b data-@key=\"@value\">1</b>")]
    [InlineData(
        "<h@(level)>1</h@(level)>",
        "<h@(level)>1</h@(level)>")]
    [InlineData(
        "<b id=\"a\" @(Model.Name)=\"x\">1</b>",
        "<b\n  id=\"a\"\n  @(Model.Name)=\"x\">1</b>")]
    [InlineData(
        "<b data-val-@(x)=\"x\"  id=\"a\">1</b>",
        "<b data-val-@(x)=\"x\"  id=\"a\">1</b>")]
    [InlineData(
        "<b @(a)@(b)>1</b>",
        "<b @(a)@(b)>1</b>")]
    [InlineData(
        "<b title=\"a\"id=\"b\">1</b>",
        "<b\n  id=\"b\"\n  title=\"a\">1</b>")]
    [InlineData(
        "<div>1</div/>",
        "<div>1</div/>")]
    [InlineData(
        "<div>1</div a=\"1\">",
        "<div>1</div\na=\"1\">")]
    [InlineData(
        "1 <a>2</a\n> 3",
        "1\n<a>2</a\n> 3")]
    [InlineData(
        "<a href=/b/>",
        "<a href=/b/>")]
    [InlineData(
        "<link href=/b/>\n<p>1</p>",
        "<link href=/b/>\n<p>1</p>")]
    [InlineData(
        "<input value=@x/>",
        "<input value=@x/>")]
    // No line of its own by its own attributes.
    [InlineData(
        "1<div hidden>2</div>3",
        "1<div hidden>2</div>3")]
    [InlineData(
        "1<div style=\"float: left\">2</div>3",
        "1<div style=\"float: left\">2</div>3")]
    [InlineData(
        """<form style="display: inline"><b>1</b></form><form style="display: inline"><b>2</b></form>""",
        "<form style=\"display: inline\"><b>1</b></form><form\n  style=\"display: inline\"><b>2</b></form>")]
    [InlineData(
        "1<dialog><b>2</b></dialog>3",
        "1<dialog>\n  <b>2</b>\n</dialog>3")]
    [InlineData(
        "<div><b>1</b><table align=\"left\"><tr><td>2</td></tr></table>3</div>",
        "<div>\n  <b>1</b><table align=\"left\">\n    <tr>\n      <td>2</td>\n    </tr>\n  </table>3\n</div>")]
    [InlineData(
        "<div><b>1</b><table align=\"@a\"><tr><td>2</td></tr></table>3</div>",
        "<div>\n  <b>1</b><table align=\"@a\">\n    <tr>\n      <td>2</td>\n    </tr>\n  </table>3\n</div>")]
    [InlineData(
        "<div><b>1</b><table align=\"center\"><tr><td>2</td></tr></table>3</div>",
        "<div>\n  <b>1</b>\n\n  <table align=\"center\">\n    <tr>\n      <td>2</td>\n    </tr>\n  </table>\n\n  3\n</div>")]
    [InlineData(
        "<svg><title>1</title><path d=\"a\"/></svg>",
        "<svg><title>1</title><path d=\"a\"/></svg>")]
    [InlineData(
        "<p>日 <b>本</b>\n1</p>",
        "<p>\n  日 <b>本</b>\n  1\n</p>")]
    public void PartsThatAreGlued(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    [Theory]
    // None or one attribute: on the tag's line while it fits. Two or more: a line each.
    [InlineData(
        "<b   >1</b >",
        "<b>1</b>")]
    [InlineData(
        "<b\n class=\"a\">1</b>",
        "<b class=\"a\">1</b>")]
    [InlineData(
        "<b a=\"1\" b=\"2\">1</b>",
        "<b\n  a=\"1\"\n  b=\"2\">1</b>")]
    [InlineData(
        "<b a = \"1\">1</b>",
        "<b a = \"1\">1</b>")]
    [InlineData(
        """<img src="a-picture-with-a-long-name-in-a-folder-with-a-long-name-of-its-own.png">""",
        "<img\n  src=\"a-picture-with-a-long-name-in-a-folder-with-a-long-name-of-its-own.png\"/>")]
    // By name, whatever the case of the letters.
    [InlineData(
        "<b B=\"1\" a=\"2\" C=\"3\">1</b>",
        "<b\n  a=\"2\"\n  B=\"1\"\n  C=\"3\">1</b>")]
    [InlineData(
        "<b b=\"1\" a=\"2\" B=\"3\">1</b>",
        "<b\n  b=\"1\"\n  a=\"2\"\n  B=\"3\">1</b>")]
    [InlineData(
        "<b b=\"1\" @* c *@ a=\"2\">1</b>",
        "<b\n  b=\"1\"\n  @* c *@\n  a=\"2\">1</b>")]
    [InlineData(
        "<b data-b=\"f()\" data-a=\"g()\">1</b>",
        "<b\n  data-b=\"f()\"\n  data-a=\"g()\">1</b>")]
    [InlineData(
        "<b title=\"f()\" data-a=\"g()\">1</b>",
        "<b\n  title=\"f()\"\n  data-a=\"g()\">1</b>")]
    // What has no content by its name ends in `/>`, and nothing else gains one.
    [InlineData(
        "<BR><hr/><input a=\"1\">",
        "<BR/>\n<hr/>\n<input a=\"1\"/>")]
    [InlineData(
        "<my-tag></my-tag><i />",
        "<my-tag></my-tag><i/>")]
    [InlineData(
        "<b b='1' a=2 c>1</b>",
        "<b\n  a=2\n  b='1'\n  c>1</b>")]
    // Behind a value without quotes that may go on, nothing new.
    [InlineData(
        "<input value=@Model.A   />",
        "<input value=\"@Model.A\"/>")]
    [InlineData(
        "<input value=@Model.A/>",
        "<input value=@Model.A/>")]
    [InlineData(
        "<input value=a>",
        "<input value=\"a\"/>")]
    [InlineData(
        "<input value=\"1\" @(a ? \"checked\" : \"\")>",
        "<input\n  value=\"1\"\n  @(a ? \"checked\" : \"\")/>")]
    [InlineData(
        "<input value=\"1\" @Model.A/>",
        "<input\n  value=\"1\"\n  @Model.A/>")]
    [InlineData(
        "<p>1</p><source src=\"a\"></source>",
        "<p>1</p>\n<source src=\"a\"></source>")]
    [InlineData(
        "<input value=@Model.A>",
        "<input value=\"@Model.A\"/>")]
    [InlineData(
        "<input value=@Model[\"x\"] />",
        "<input value=\"@Model[\"x\"]\"/>")]
    [InlineData(
        "<my-tag for=Name />",
        "<my-tag for=\"Name\"/>")]
    [InlineData(
        "<input value=a@(b)c />",
        "<input value=\"a@(b)c\"/>")]
    [InlineData(
        "<input a=1 b=2 />",
        "<input\n  a=1\n  b=\"2\"/>")]
    [InlineData(
        "<input value=a id=\"b\" />",
        "<input\n  id=\"b\"\n  value=\"a\"/>")]
    [InlineData(
        "<input class=\"b\" id=@a />",
        "<input\n  class=\"b\"\n  id=\"@a\"/>")]
    [InlineData(
        "<input title=\"b\" id=@a />",
        "<input\n  id=\"@a\"\n  title=\"b\"/>")]
    [InlineData(
        "<input value=a/>",
        "<input value=a/>")]
    [InlineData(
        "<img src=/a/ />",
        "<img src=\"/a/\"/>")]
    [InlineData(
        "<p><input disabled /></p>",
        "<p>\n  <input disabled/>\n</p>")]
    [InlineData(
        "<p><input @a /></p>",
        "<p>\n  <input @a/>\n</p>")]
    [InlineData(
        "<input @(a ? \"maxlength=5\" : \"\") />",
        "<input @(a ? \"maxlength=5\" : \"\") />")]
    [InlineData(
        "<input @(a ? \"maxlength=5\" : \"\")/>",
        "<input @(a ? \"maxlength=5\" : \"\")/>")]
    [InlineData(
        "<input @(a ? \"maxlength=5\" : \"\")>",
        "<input @(a ? \"maxlength=5\" : \"\")>")]
    [InlineData(
        "<p><input @Html.Raw(\"a=\\\"5\\\"\") /></p>",
        "<p>\n  <input @Html.Raw(\"a=\\\"5\\\"\")/>\n</p>")]
    [InlineData(
        "<input value=a\"b />",
        "<input value=a\"b />")]
    [InlineData(
        "<input value=@Html.Raw(a) />",
        "<input value=@Html.Raw(a) />")]
    [InlineData(
        "<input value=@Html.Raw(a)>",
        "<input value=@Html.Raw(a)>")]
    [InlineData(
        "<input value=@Json.Serialize(a) />",
        "<input value=@Json.Serialize(a) />")]
    [InlineData(
        "<input value=@Html.NameFor(m => m.A) />",
        "<input value=\"@Html.NameFor(m => m.A)\"/>")]
    [InlineData(
        "<input value=a title=\"@b\" />",
        "<input\n  value=a\n  title=\"@b\" />")]
    [InlineData(
        "<input value=a title=\"@b\">",
        "<input\n  value=a\n  title=\"@b\">")]
    [InlineData(
        "<input value=@a disabled />",
        "<input\n  value=@a\n  disabled />")]
    [InlineData(
        "<input value=@a type=\"b\">",
        "<input\n  value=@a\n  type=\"b\">")]
    [InlineData(
        "<input value=@a type=\"b\" disabled />",
        "<input\n  value=@a\n  type=\"b\"\n  disabled/>")]
    [InlineData(
        "<input value=a data-b=\"@c\" />",
        "<input\n  data-b=\"@c\"\n  value=\"a\"/>")]
    [InlineData(
        "<img alt=a src=~/@b />",
        "<img\n  alt=a\n  src=\"~/@b\"/>")]
    [InlineData(
        "<link href=/a?b=c&d=@e />",
        "<link href=\"/a?b=c&d=@e\"/>")]
    [InlineData(
        "<input value=a'b />",
        "<input value=\"a'b\"/>")]
    [InlineData(
        "<input value=a=b/>",
        "<input value=a=b/>")]
    [InlineData(
        "<input value=a=b c />",
        "<input value=a=b c />")]
    [InlineData(
        "<input value=a=b @c />",
        "<input value=a=b @c />")]
    [InlineData(
        "<input @if (a) { <text>b</text> } title=\"c\" />",
        "<input\n  @if (a) { <text>b</text> }\n  title=\"c\"/>")]
    [InlineData(
        "<img @(a)k=v>",
        "<img @(a)k=v>")]
    [InlineData(
        "<img @(a)k=v />",
        "<img @(a)k=v />")]
    [InlineData(
        "<img @(a)k=v/>",
        "<img @(a)k=v/>")]
    [InlineData(
        "<img @(Model.Null)k=v>",
        "<img @(Model.Null)k=v>")]
    [InlineData(
        "<img @(Model.Null)k=v />",
        "<img @(Model.Null)k=v />")]
    [InlineData(
        "<img @(Model.Null)k=v/>",
        "<img @(Model.Null)k=v/>")]
    [InlineData(
        "<img x-@(a)-k=v>",
        "<img x-@(a)-k=v>")]
    [InlineData(
        "<img @a-id =v />",
        "<img @a-id =v />")]
    [InlineData(
        "<input type=\"checkbox\" @(Model.Pick)-id=@Model.Count>",
        "<input\n  type=\"checkbox\"\n  @(Model.Pick)-id=@Model.Count>")]
    [InlineData(
        "<input type=\"checkbox\" @(Model.Pick)-id=@Model.Count />",
        "<input\n  type=\"checkbox\"\n  @(Model.Pick)-id=@Model.Count />")]
    [InlineData(
        "<input type=\"checkbox\" @(Model.Pick)-id=@Model.Count/>",
        "<input\n  type=\"checkbox\"\n  @(Model.Pick)-id=@Model.Count/>")]
    [InlineData(
        "<input value= />",
        "<input value= />")]
    public void Tags(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    // By name, but for values that may change what another one reads, and entries of one
    // dictionary, which a tag helper takes in the order they are written.
    [Theory]
    [InlineData(
        "<b title=\"@a\" id=\"@b\">1</b>",
        "<b\n  id=\"@b\"\n  title=\"@a\">1</b>")]
    [InlineData(
        "<b title=\"@a()\" id=\"b\">1</b>",
        "<b\n  id=\"b\"\n  title=\"@a()\">1</b>")]
    [InlineData(
        "<b title=\"@nameof(A)\" id=\"@b\">1</b>",
        "<b\n  id=\"@b\"\n  title=\"@nameof(A)\">1</b>")]
    [InlineData(
        "<b title=\"@(++i)\" id=\"@i\">1</b>",
        "<b\n  title=\"@(++i)\"\n  id=\"@i\">1</b>")]
    [InlineData(
        "<b title=\"@q.Dequeue()\" id=\"@q.Count\">1</b>",
        "<b\n  title=\"@q.Dequeue()\"\n  id=\"@q.Count\">1</b>")]
    [InlineData(
        "<x-y b=\"Next()\" a=\"Next()\" />",
        "<x-y\n  b=\"Next()\"\n  a=\"Next()\"/>")]
    [InlineData(
        "<x-y b=\"Next()\" a=\"1\" />",
        "<x-y\n  a=\"1\"\n  b=\"Next()\"/>")]
    [InlineData(
        """<a class="c" asp-route-b="1" asp-all-route-data="d" asp-route-a="2" asp-page="p">1</a>""",
        "<a\n  asp-page=\"p\"\n  asp-route-b=\"1\"\n  asp-all-route-data=\"d\"\n  asp-route-a=\"2\"\n  class=\"c\">1</a>")]
    [InlineData(
        "<a class=\"c\" asp-all-route-data=\"d\" asp-page=\"p\">1</a>",
        "<a\n  asp-all-route-data=\"d\"\n  asp-page=\"p\"\n  class=\"c\">1</a>")]
    [InlineData(
        "<component type=\"t\" param-b=\"1\" params=\"p\" param-a=\"2\" />",
        "<component\n  param-b=\"1\"\n  params=\"p\"\n  param-a=\"2\"\n  type=\"t\"/>")]
    [InlineData(
        "<partial view-data-b=\"1\" view-data=\"v\" name=\"n\" />",
        "<partial\n  name=\"n\"\n  view-data-b=\"1\"\n  view-data=\"v\"/>")]
    [InlineData(
        "<b data-a-b=\"1\" data-a=\"2\">1</b>",
        "<b\n  data-a=\"2\"\n  data-a-b=\"1\">1</b>")]
    [InlineData(
        "<b title=@a id=\"b\">1</b>",
        "<b\n  title=@a\n  id=\"b\">1</b>")]
    [InlineData(
        "<b title=\"1\" id=@a class=\"b\">1</b>",
        "<b\n  title=\"1\"\n  id=@a\n  class=\"b\">1</b>")]
    [InlineData(
        "<b title=\"@Html.Raw(a)\" id=\"b\">1</b>",
        "<b\n  title=\"@Html.Raw(a)\"\n  id=\"b\">1</b>")]
    [InlineData(
        "<b :=\"a\" id=\"b\">1</b>",
        "<b\n  :=\"a\"\n  id=\"b\">1</b>")]
    [InlineData(
        "<b v-bind.prop=\"a\" id=\"b\">1</b>",
        "<b\n  v-bind.prop=\"a\"\n  id=\"b\">1</b>")]
    [InlineData(
        "<b v-bind=\"a\" id=\"b\">1</b>",
        "<b\n  v-bind=\"a\"\n  id=\"b\">1</b>")]
    public void TheOrderOfAttributes(
        string view,
        string expected)
        => Assert.Equal(
            expected,
            Format(view));

    private static string Format(
        string view)
    {
        var formatted
            = ViewFormatter.Format(
                view,
                new ViewOptions(),
                _ => new TokenPieces());

        Assert.True(
            formatted.Text is not null
                && formatted
                    .Kept
                    .Count
                    == 0,
            $"{formatted.Message} {string.Join('\n', formatted.Kept)}");

        return formatted.Text;
    }
}
