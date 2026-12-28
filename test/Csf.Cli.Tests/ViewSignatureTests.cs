using Csf.Razor;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The check that a formatted view is the same page (spec § 13): what it has to notice, and
/// what csf's layout may change.
/// </summary>
public sealed class ViewSignatureTests
{
    [Theory]
    // A gap is visible beside an element in a sentence, a word and an expression.
    [InlineData(
        "<b>1</b><i>2</i>",
        "<b>1</b> <i>2</i>")]
    [InlineData(
        "<b>1</b> <i>2</i>",
        "<b>1</b><i>2</i>")]
    [InlineData(
        "<b>1</b>.",
        "<b>1</b> .")]
    [InlineData(
        "<b>1</b> 2",
        "<b>1</b>2")]
    [InlineData(
        "<b>1</b>",
        "<b> 1</b>")]
    [InlineData(
        "<b>1 </b>",
        "<b>1</b>")]
    [InlineData(
        "<my-tag>1</my-tag>",
        "<my-tag> 1 </my-tag>")]
    [InlineData(
        "<button>1</button>",
        "<button>\n  1\n</button>")]
    [InlineData(
        "@Model.A%",
        "@Model.A %")]
    [InlineData(
        "@Model.A @Model.B",
        "@(Model.A)@Model.B")]
    [InlineData(
        "<img src=\"a\"><img src=\"b\">",
        "<img src=\"a\">\n<img src=\"b\">")]
    [InlineData(
        "<p><b>1</b><i>2</i></p>",
        "<p><b>1</b> <i>2</i></p>")]
    // In code too.
    [InlineData(
        "<b>@if (a) {<i>1</i>}</b>",
        "<b>@if (a) { <i>1</i> }</b>")]
    [InlineData(
        "<b>@if (a) { <i>1</i> }</b>",
        "<b>@if (a) {<i>1</i>}</b>")]
    [InlineData(
        "<b>@foreach (var x in y) {<i>1</i>}</b>",
        "<b>@foreach (var x in y) {<i>1</i> }</b>")]
    // Whitespace that is there stays, beside a block element as well.
    [InlineData(
        "<p> 1 </p>",
        "<p>1</p>")]
    [InlineData(
        "<p>1</p> <p>2</p>",
        "<p>1</p><p>2</p>")]
    // A blank line behind a directive is output, and so is a line break at the end.
    [InlineData(
        "@model A\n<b>1</b>",
        "@model A\n\n<b>1</b>")]
    [InlineData(
        "<b>1</b>",
        "<b>1</b>\n")]
    [InlineData(
        "<b>1</b>\n",
        "<b>1</b>")]
    // Tags, attributes, words.
    [InlineData(
        "<b>1</b>",
        "<i>1</i>")]
    [InlineData(
        "<b>1</b>",
        "<B>1</B>")]
    [InlineData(
        "<b>1</b><b></b>",
        "<b>1</b>")]
    [InlineData(
        "<b>1</b>",
        "<b>2</b>")]
    [InlineData(
        "<b>1 2</b>",
        "<b>2 1</b>")]
    [InlineData(
        "<b class=\"a\">1</b>",
        "<b class=\"b\">1</b>")]
    [InlineData(
        "<b class=\"a b\">1</b>",
        "<b class=\"a  b\">1</b>")]
    [InlineData(
        "<b class=\"a\nb\">1</b>",
        "<b class=\"a b\">1</b>")]
    [InlineData(
        "<b class=\"a\">1</b>",
        "<b class='a'>1</b>")]
    [InlineData(
        "<b class=\"a\" hidden>1</b>",
        "<b class=\"a\">1</b>")]
    [InlineData(
        "<b class=\"a\">1</b>",
        "<b class=\"a\" class=\"a\">1</b>")]
    [InlineData(
        "<b class=\"@Model.A\">1</b>",
        "<b class=\"@Model.B\">1</b>")]
    [InlineData(
        "<b @@click=\"a\" title=\"b\">1</b>",
        "<b click=\"a\" @@title=\"b\">1</b>")]
    [InlineData(
        "<div/>",
        "<div>")]
    [InlineData(
        "<b>&nbsp;</b>",
        "<b> </b>")]
    [InlineData(
        "<b>1\u00A02</b>",
        "<b>1 2</b>")]
    [InlineData(
        "<b>a@@b</b>",
        "<b>a@b</b>")]
    // Content kept byte for byte.
    [InlineData(
        "<textarea> 1</textarea>",
        "<textarea>1</textarea>")]
    [InlineData(
        "<textarea>1\n2</textarea>",
        "<textarea>1 2</textarea>")]
    [InlineData(
        "<pre>1\n  2</pre>",
        "<pre>1\n    2</pre>")]
    [InlineData(
        "<pre><b>1</b>  2</pre>",
        "<pre><b>1</b> 2</pre>")]
    [InlineData(
        "<script>a();\nb();</script>",
        "<script>a(); b();</script>")]
    [InlineData(
        "<style>a { }</style>",
        "<style>a {}</style>")]
    [InlineData(
        "@{\n  @:a  b\n}",
        "@{\n  @:a b\n}")]
    // Comments.
    [InlineData(
        "<b>1</b> @* why *@",
        "<b>1</b>")]
    [InlineData(
        "<b>1</b> @* why *@",
        "<b>1</b> @* what *@")]
    [InlineData(
        "<b>1</b> <!-- why --> 2",
        "<b>1</b> 2")]
    [InlineData(
        "@{\n  // why\n  A();\n}",
        "@{\n  A();\n}")]
    [InlineData(
        "@{\n  A(/* why */ 1);\n}",
        "@{\n  A(1);\n}")]
    // C# and directives.
    [InlineData(
        "@Model.A",
        "@Model.B")]
    [InlineData(
        "@Model.A.B",
        "@Model.A\n.B")]
    [InlineData(
        "@(a + b)",
        "@(a - b)")]
    [InlineData(
        "@await A.B()",
        "@(A.B())")]
    [InlineData(
        "@{\n  A();\n  B();\n}",
        "@{\n  A();\n}")]
    [InlineData(
        "@if (a) { <b>1</b> } else { <b>2</b> }",
        "@if (a) { <b>2</b> } else { <b>1</b> }")]
    [InlineData(
        "@if (a) { <b>1</b> }",
        "@if (b) { <b>1</b> }")]
    [InlineData(
        "@functions {\n  int A;\n}",
        "@functions {\n  int B;\n}")]
    [InlineData(
        "@section A { <b>1</b> }",
        "@section B { <b>1</b> }")]
    [InlineData(
        "@model A\n@using B\n",
        "@model A\n")]
    [InlineData(
        "@model A\n",
        "@model B\n")]
    [InlineData(
        "@addTagHelper *, A\n@removeTagHelper *, B\n",
        "@removeTagHelper *, B\n@addTagHelper *, A\n")]
    // Parts of a name that C# is in, glued or not: a browser reads another attribute.
    [InlineData(
        "<img @(a)k=v>",
        "<img @(a)k=\"v\"/>")]
    [InlineData(
        "<img @a-id =v />",
        "<img @a-id =\"v\"/>")]
    [InlineData(
        "<b data-@key=\"@value\">1</b>",
        "<b data- @key =\"@value\">1</b>")]
    [InlineData(
        "<b data-val-@(x)=\"y\">1</b>",
        "<b data-val- @(x) =\"y\">1</b>")]
    [InlineData(
        "<b @(Model.Name)=\"x\">1</b>",
        "<b @(Model.Name) =\"x\">1</b>")]
    [InlineData(
        "<b @(a)@(b)>1</b>",
        "<b @(a) @(b)>1</b>")]
    [InlineData(
        "<b @(a) @(b)>1</b>",
        "<b @(a)@(b)>1</b>")]
    [InlineData(
        "<h@(level)>1</h@(level)>",
        "<h @(level)>1</h @(level)>")]
    [InlineData(
        "<h@(level)>1</h@(level)>",
        "<h@(level)>1</h>@(level)>")]
    // An end tag with something in it.
    [InlineData(
        "<b>1</b\n> 2",
        "<b>1</b>\n> 2")]
    [InlineData(
        "<div>1</div/>",
        "<div>1</div>\n/>")]
    [InlineData(
        "<div>1</div a=\"1\">",
        "<div>1</div>\na=\"1\">")]
    // Content kept byte for byte where no element of Razor's holds it.
    [InlineData(
        "@if (a)\n{\n  @:<pre class=\"x\">\n}\nelse\n{\n  @:<pre>\n}\n1   2\n  3\n</pre>",
        "@if (a)\n{\n  @:<pre class=\"x\">\n}\nelse\n{\n  @:<pre>\n}\n1 2 3\n</pre>")]
    [InlineData(
        "<div>\n<textarea>\n1   2\n</div>",
        "<div>\n<textarea>\n1 2\n</div>")]
    [InlineData(
        "@if (a)\n{\n  @:<script>\n}\na(); // b\nc();\n</script>",
        "@if (a)\n{\n  @:<script>\n}\na(); // b c();\n</script>")]
    [InlineData(
        "@if (a)\n{\n  @:<style>\n}\na { content: \"x   y\" }\n</style>",
        "@if (a)\n{\n  @:<style>\n}\na { content: \"x y\" }\n</style>")]
    [InlineData(
        "<textarea>\n1   2\n",
        "<textarea>\n1   2")]
    // Strings in a directive.
    [InlineData(
        "@attribute [A(\"1  2\")]\n",
        "@attribute [A(\"1 2\")]\n")]
    [InlineData(
        "@page \"/a  b/{id}\"\n",
        "@page \"/a b/{id}\"\n")]
    // Whitespace in front of an expression is output, and none is in front of a statement.
    [InlineData(
        "<b>\n@if (a)\n{\n<text>$</text>\n}\n@c\n</b>",
        "<b>\n@if (a)\n{\n<text>$</text>\n}\n  @c\n</b>")]
    [InlineData(
        "@if (a)\n{\n  <text>1</text>\n}\n  @b\n",
        "@if (a)\n{\n  <text>1</text>\n}\n@b\n")]
    [InlineData(
        "  @Model.A\n",
        "@Model.A\n")]
    [InlineData(
        "@if (a)\n{\n  <text>1</text>\n} @b\n",
        "@if (a)\n{\n  <text>1</text>\n}\n@b\n")]
    // A value that changes what another one reads.
    [InlineData(
        "<b title=\"@(++i)\" id=\"@i\">1</b>",
        "<b id=\"@i\" title=\"@(++i)\">1</b>")]
    [InlineData(
        "<b title=\"@q.Dequeue()\" data-a=\"@q.Count\">1</b>",
        "<b data-a=\"@q.Count\" title=\"@q.Dequeue()\">1</b>")]
    [InlineData(
        "<a asp-route-b=\"1\" asp-all-route-data=\"c\">1</a>",
        "<a asp-all-route-data=\"c\" asp-route-b=\"1\">1</a>")]
    [InlineData(
        "<a asp-route-b=\"1\" asp-route-a=\"2\">1</a>",
        "<a asp-route-a=\"2\" asp-route-b=\"1\">1</a>")]
    // A value without quotes ends at whitespace or `>`, not at a slash.
    [InlineData(
        "<a href=/b/>1</a>",
        "<a href=/b />1</a>")]
    [InlineData(
        "<input value=@a/>",
        "<input value=@a />")]
    // C# that writes to the page itself, with a gap behind it or without.
    [InlineData(
        "<b>@{ Write(\"$\");\n<i>5</i>\n}</b>",
        "<b>@{ Write(\"$\");\n  <i>5</i>\n}</b>")]
    [InlineData(
        "<b>@{\nHtml.RenderPartial(\"a\");\n<i>5</i>\n}</b>",
        "<b>@{\nHtml.RenderPartial(\"a\");\n  <i>5</i>\n}</b>")]
    [InlineData(
        "<b>@{\nA();\n<i>5</i>\nvoid A() { WriteLiteral(\"$\"); }\n}</b>",
        "<b>@{\nA();\n  <i>5</i>\nvoid A() { WriteLiteral(\"$\"); }\n}</b>")]
    // On one way through the C# there is a gap, on another there is none.
    [InlineData(
        "<b>1@if (a) {<i>2</i>}\n@c</b>",
        "<b>1@if (a) { <i>2</i> }\n@c</b>")]
    [InlineData(
        "<b>@foreach (var x in y) {@x}</b>",
        "<b>@foreach (var x in y) {@x <text> </text>}</b>")]
    [InlineData(
        "<b>@switch (a) { case 1:<i>1</i>break; default:<i>2</i>break; }</b>",
        "<b>@switch (a) { case 1: <i>1</i>break; default:<i>2</i>break; }</b>")]
    // In a page without a tag every character counts.
    [InlineData(
        "A: *\n\nB:  1\n",
        "A: *\nB:  1\n")]
    [InlineData(
        "A: *\nB:  1\n",
        "A: *\nB: 1\n")]
    [InlineData(
        "A: *\n@if (a)\n{\n<text>B:  1\n</text>\n}\n",
        "A: *\n@if (a)\n{\n<text>B: 1\n</text>\n}\n")]
    // Razor drops the line break behind the C#, here the only gap in the end tag.
    [InlineData(
        "<li>a < b\n@{ i++; }  \n</li foo=\"1\">",
        "<li>a < b\n\n@{\n  i++;\n}\n\n</li\nfoo=\"1\">")]
    // A value without quotes whose C# writes nothing takes what stands behind it.
    [InlineData(
        "<input value=@a>",
        "<input value=@a />")]
    [InlineData(
        "<input value=@a title=>",
        "<input value=@a title= />")]
    [InlineData(
        "<input value=/b/ >",
        "<input value=/b/ />")]
    [InlineData(
        "<input value=@a />",
        "<input value=@a/>")]
    [InlineData(
        "<input value=@a class=\"b\">",
        "<input class=\"b\" value=@a>")]
    [InlineData(
        "<input value=@a class=\"b\" id=\"c\">",
        "<input class=\"b\" value=@a id=\"c\">")]
    [InlineData(
        "<input id=\"c\" value=@a class=\"b\">",
        "<input class=\"b\" id=\"c\" value=@a>")]
    [InlineData(
        "<input @(a ? \"value=\" : \"\")>",
        "<input @(a ? \"value=\" : \"\") />")]
    [InlineData(
        "<input @Html.Raw(a)/>",
        "<input @Html.Raw(a) />")]
    // A `/` right behind a value that has no quotes, may have none, or comes to stand there.
    [InlineData(
        "<input value=a />",
        "<input value=a/>")]
    [InlineData(
        "<input value=a/>",
        "<input value=\"a\"/>")]
    [InlineData(
        "<input value=@a/>",
        "<input value=\"@a\"/>")]
    [InlineData(
        "<input value=a title=\"@b\" />",
        "<input value=a title=\"@b\"/>")]
    [InlineData(
        "<input value=a @b />",
        "<input value=a @b/>")]
    [InlineData(
        "<input value=@a disabled />",
        "<input value=@a disabled/>")]
    [InlineData(
        "<input value=@a title=\"@b\" disabled />",
        "<input value=@a title=\"@b\" disabled/>")]
    [InlineData(
        "<input value=@a title=\"b\">",
        "<input value=@a title=\"b\"/>")]
    [InlineData(
        "<input value=@a class=\"b\" title=\"@c\" />",
        "<input value=@a class=\"b\" title=\"@c\"/>")]
    [InlineData(
        "<input @(a ? \"maxlength=5\" : \"\") />",
        "<input @(a ? \"maxlength=5\" : \"\")/>")]
    [InlineData(
        "<input @($\"maxlength={a}\") />",
        "<input @($\"maxlength={a}\")/>")]
    [InlineData(
        "<input @(\"a=\\\"5\\\"\") />",
        "<input @(\"a=\\\"5\\\"\")/>")]
    [InlineData(
        "<input @if (a) { <text>maxlength=5</text> } />",
        "<input @if (a) { <text>maxlength=5</text> }/>")]
    // Quotes: around the last value and in front of a `/>`, and not where C# may write one.
    [InlineData(
        "<a href=@a>1</a>",
        "<a href=\"@a\">1</a>")]
    [InlineData(
        "<input value=@a>",
        "<input value=\"@a\">")]
    [InlineData(
        "<input value=@a />",
        "<input value='@a'/>")]
    [InlineData(
        "<input value=@a />",
        "<input value=\" @a\"/>")]
    [InlineData(
        "<input value=@a />",
        "<input value=\"@b\"/>")]
    [InlineData(
        "<input value=@a class=\"b\" />",
        "<input value=\"@a\" class=\"b\"/>")]
    [InlineData(
        "<input value=@Html.Raw(a) />",
        "<input value=\"@Html.Raw(a)\"/>")]
    [InlineData(
        "<input value=@Json.Serialize(a) />",
        "<input value=\"@Json.Serialize(a)\"/>")]
    [InlineData(
        "@{ var a = Html.Raw(b); }<input value=@a />",
        "@{ var a = Html.Raw(b); }<input value=\"@a\"/>")]
    [InlineData(
        "<input value=@if (a) { <text>1</text> } />",
        "<input value=\"@if (a) { <text>1</text> }\"/>")]
    [InlineData(
        "<input value=1@* 2 *@ />",
        "<input value=\"1@* 2 *@\"/>")]
    // The later of two wins.
    [InlineData(
        "<div v-bind=\"a\" id=\"b\">1</div>",
        "<div id=\"b\" v-bind=\"a\">1</div>")]
    [InlineData(
        "@inject A X\n@inject B X\n<b>1</b>",
        "@inject B X\n@inject A X\n<b>1</b>")]
    // ASP.NET compares the text of an option without a value.
    [InlineData(
        "<option>1</option>",
        "<option>\n  1\n</option>")]
    [InlineData(
        "<option> 1  2 </option>",
        "<option> 1 2 </option>")]
    [InlineData(
        "<option selected>1\n2</option>",
        "<option selected>1 2</option>")]
    [InlineData(
        "<select>@foreach (var x in y) { <option>@x </option> }</select>",
        "<select>@foreach (var x in y) { <option>@x</option> }</select>")]
    // A text may hold `<`; its lines count.
    [InlineData(
        "See <https://a.b/c>\n  or 1",
        "See <https://a.b/c> or 1")]
    [InlineData(
        "Mail <a@@b.c>\n\n1",
        "Mail <a@@b.c>\n1")]
    [InlineData(
        "List<string>\n  1",
        "List<string> 1")]
    [InlineData(
        "Fill in <title>\n and <your name>\n1",
        "Fill in <title> and <your name> 1")]
    [InlineData(
        "a <input>\n  b <table>",
        "a <input> b <table>")]
    [InlineData(
        "/// <summary>\n/// 1\n/// </summary>\n2",
        "/// <summary> /// 1 /// </summary> 2")]
    // An element's own style, whatever way it is written.
    [InlineData(
        "<div style=\"white-space: pre\">1  2</div>",
        "<div style=\"white-space: pre\">1 2</div>")]
    [InlineData(
        "<div style=\"white-space:pre-line\">1</div>",
        "<div style=\"white-space:pre-line\">\n  1\n</div>")]
    [InlineData(
        "<b style='color: red;WHITE-SPACE : break-spaces !important'>1  2</b>",
        "<b style='color: red;WHITE-SPACE : break-spaces !important'>1 2</b>")]
    [InlineData(
        "<div style=\"white-space: pre-wrap\"><p>1</p><div>2  3</div>4  5</div>",
        "<div style=\"white-space: pre-wrap\"><p>1</p><div>2  3</div>4 5</div>")]
    [InlineData(
        "<div style=\"white-space&#58; pre\">1  2</div>",
        "<div style=\"white-space&#58; pre\">1 2</div>")]
    [InlineData(
        "<div style=\"white-space: @a\">1  2</div>",
        "<div style=\"white-space: @a\">1 2</div>")]
    [InlineData(
        "<div style=\"@a\">1  2</div>",
        "<div style=\"@a\">1 2</div>")]
    [InlineData(
        "<div style=\"color: red; @a\">1  2</div>",
        "<div style=\"color: red; @a\">1 2</div>")]
    [InlineData(
        "<div style=\"@(a ? \"white-space: pre\" : \"\")\">1  2</div>",
        "<div style=\"@(a ? \"white-space: pre\" : \"\")\">1 2</div>")]
    [InlineData(
        "<div @Html.Raw(\"style='white-space:pre'\")>1  2</div>",
        "<div @Html.Raw(\"style='white-space:pre'\")>1 2</div>")]
    [InlineData(
        "<div style=\"white-space-collapse: preserve\">1  2</div>",
        "<div style=\"white-space-collapse: preserve\">1 2</div>")]
    [InlineData(
        "<div xml:space=\"preserve\">1  2</div>",
        "<div xml:space=\"preserve\">1 2</div>")]
    [InlineData(
        "@if (a)\n{\n  @:<div style=\"white-space: pre\">\n}\n1  2\n</div>",
        "@if (a)\n{\n  @:<div style=\"white-space: pre\">\n}\n1 2\n</div>")]
    [InlineData(
        "<div>@Html.Raw(\"<pre>\")\n1  2\n@Html.Raw(\"</pre>\")</div>",
        "<div>@Html.Raw(\"<pre>\")\n1 2\n@Html.Raw(\"</pre>\")</div>")]
    [InlineData(
        "<iframe src=\"a\">1  2</iframe>",
        "<iframe src=\"a\">1 2</iframe>")]
    // A block element that is none, or not in its line.
    [InlineData(
        "1<div style=\"display: inline\">2</div>",
        "1 <div style=\"display: inline\">2</div>")]
    [InlineData(
        "<div style=\"display:inline\">1</div>",
        "<div style=\"display:inline\"> 1</div>")]
    [InlineData(
        "1<div style=\"float: left\">2</div>3",
        "1<div style=\"float: left\">2</div> 3")]
    [InlineData(
        "1<div style=\"position:absolute\">2</div>3",
        "1 <div style=\"position:absolute\">2</div>3")]
    [InlineData(
        "1<div hidden>2</div>3",
        "1\n<div hidden>2</div>3")]
    [InlineData(
        "1<div popover id=\"a\">2</div>3",
        "1<div popover id=\"a\">2</div>\n3")]
    [InlineData(
        "1<dialog>2</dialog>3",
        "1<dialog>2</dialog> 3")]
    [InlineData(
        "1<div @(a ? \"hidden\" : \"\")>2</div>3",
        "1 <div @(a ? \"hidden\" : \"\")>2</div>3")]
    [InlineData(
        "@if (a)\n{\n  @:<div hidden>2</div>3\n}",
        "@if (a)\n{\n  @:<div hidden>2</div> 3\n}")]
    // A name of HTML that is none here.
    [InlineData(
        "<svg><title>1</title><path d=\"a\" /></svg>",
        "<svg> <title>1</title><path d=\"a\" /></svg>")]
    [InlineData(
        "<title>1<p>2</title>",
        "<title>1 <p>2</title>")]
    [InlineData(
        "<p>1</p><source>2</source>",
        "<p>1</p><source />2</source>")]
    [InlineData(
        "<p>1</p><img></img>",
        "<p>1</p><img /></img>")]
    // An end tag that closes nothing, and a tag that a tag in it ends.
    [InlineData(
        "1</div>2",
        "1</div> 2")]
    [InlineData(
        "<a <div>1</div></a>2</div>3",
        "<a <div>1</div></a>2</div> 3")]
    [InlineData(
        "<b @if (a) { <i>1</i> }title=\"2\"&nbsp;>3</b>",
        "<b @if (a) { <i>1</i> }title=\"2\" &nbsp;>3</b>")]
    // What a browser reads as a comment up to the next `>`, which a tag has.
    [InlineData(
        "<x></ 1 <div>2</div>3</x>",
        "<x></ 1 <div> 2</div>3</x>")]
    [InlineData(
        "<x><! 1 <div>2</div>3</x>",
        "<x><! 1 <div>2</div> 3</x>")]
    // `Html.Raw` may write a quote.
    [InlineData(
        "<b title=\"@Html.Raw(a)\" id=\"b\">1</b>",
        "<b id=\"b\" title=\"@Html.Raw(a)\">1</b>")]
    // A name that goes on behind C# or a comment.
    [InlineData(
        "<p>1</p><pre>2</pre@if (a) { <i>3</i> }>4 5",
        "<p>1</p><pre>2</pre@if (a) { <i>3</i> }>4  5")]
    [InlineData(
        "<div><p@* 1 *@re>2\n3</pre></div>",
        "<div><p@* 1 *@re>2 3</pre></div>")]
    // An end tag in a text element is none, and a function may leave an element open.
    [InlineData(
        "<div style=\"white-space: pre\"><script>\"</div>\"</script>1 2</div>",
        "<div style=\"white-space: pre\"><script>\"</div>\"</script>1  2</div>")]
    [InlineData(
        "<div xml:space=\"preserve\">@if (a) { @:<textarea>\n }</div>1</textarea>2</div>",
        "<div xml:space=\"preserve\">@if (a) { @:<textarea>\n }</div>1</textarea> 2</div>")]
    [InlineData(
        "@{ void F() { @:<pre>\n } F(); }<b>1 2</b>",
        "@{ void F() { @:<pre>\n } F(); }<b>1  2</b>")]
    // XML, where every character counts.
    [InlineData(
        "<?xml version=\"1.0\"?>\n<p>1</p>",
        "<?xml version=\"1.0\"?>\n<p>\n  1\n</p>")]
    [InlineData(
        "<rss><p>1</p><title>2</title></rss>",
        "<rss><p>1</p>\n<title>2</title></rss>")]
    [InlineData(
        "<a:b><p>1  2</p></a:b>",
        "<a:b><p>1 2</p></a:b>")]
    [InlineData(
        "<urls xmlns=\"http://a.b/c\"><p>1</p></urls>",
        "<urls xmlns=\"http://a.b/c\"> <p>1</p></urls>")]
    [InlineData(
        "@{ Response.ContentType = \"text/xml\"; }<p>1</p><p>2</p>",
        "@{ Response.ContentType = \"text/xml\"; }<p>1</p> <p>2</p>")]
    [InlineData(
        "<link>1</link><p>2</p>",
        "<link />1</link><p>2</p>")]
    // Code of a script.
    [InlineData(
        "<p>{{ a ? 'b c' : 'd' }}</p>",
        "<p>{{ a ? 'b\nc' : 'd' }}</p>")]
    [InlineData(
        "<p>{{ a }}</p>",
        "<p>{{a }}</p>")]
    [InlineData(
        "<p>{{ a  <b>1</b> }}</p>",
        "<p>{{ a <b>1</b> }}</p>")]
    [InlineData(
        "<p>{{ @a  b }}</p>",
        "<p>{{ @a b }}</p>")]
    // Vue drops a gap between two elements when there is a line break in it.
    [InlineData(
        "<p>{{ a }}</p><b>1</b> <i>2</i>",
        "<p>{{ a }}</p><b>1</b>\n<i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> <i>2</i>",
        "<b v-if=\"a\">1</b>\n<i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b>\n<i>2</i>",
        "<b v-if=\"a\">1</b> <i>2</i>")]
    [InlineData(
        "<b :title=\"a\">1</b> <i>2</i>",
        "<b :title=\"a\">1</b>\n<i>2</i>")]
    [InlineData(
        "<b @@click=\"a\">1</b> <i>2</i>",
        "<b @@click=\"a\">1</b>\n<i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> @* c *@<i>2</i>",
        "<b v-if=\"a\">1</b> @* c *@\n<i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> <!-- c --> <i>2</i>",
        "<b v-if=\"a\">1</b> <!-- c -->\n<i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> @if (a) { <i>2</i> }",
        "<b v-if=\"a\">1</b>\n@if (a) { <i>2</i> }")]
    [InlineData(
        "<b v-if=\"a\">1</b> @Html.Partial(\"a\")",
        "<b v-if=\"a\">1</b>\n@Html.Partial(\"a\")")]
    [InlineData(
        "<b v-if=\"a\">1</b>@if (a) { <i>2</i> }<b>3</b>",
        "<b v-if=\"a\">1</b>@if (a) { <i>2</i>\n}<b>3</b>")]
    [InlineData(
        "@foreach (var a in b) { <i v-if=\"a\">2</i> }",
        "@foreach (var a in b) { <i v-if=\"a\">2</i>\n}")]
    // A page that says it is no HTML.
    [InlineData(
        "@{ Response.ContentType = \"text/plain\"; }1   2 <p>3</p>",
        "@{ Response.ContentType = \"text/plain\"; }1 2 <p>3</p>")]
    [InlineData(
        """@{ Context.Response.ContentType = a ? "text/css; charset=utf-8" : "text/html"; }1   2 <p>3</p>""",
        """@{ Context.Response.ContentType = a ? "text/css; charset=utf-8" : "text/html"; }1 2 <p>3</p>""")]
    [InlineData(
        "@{ Response.ContentType = $\"text/calendar; method={a}\"; }1   2 <p>3</p>",
        "@{ Response.ContentType = $\"text/calendar; method={a}\"; }1 2 <p>3</p>")]
    [InlineData(
        "@{ Response.Headers[\"content-type\"] = \"text/csv\"; }1   2 <p>3</p>",
        "@{ Response.Headers[\"content-type\"] = \"text/csv\"; }1 2 <p>3</p>")]
    [InlineData(
        "@{ Response.Headers[HeaderNames.ContentType] = \"text/csv\"; }1   2 <p>3</p>",
        "@{ Response.Headers[HeaderNames.ContentType] = \"text/csv\"; }1 2 <p>3</p>")]
    [InlineData(
        "@{ Response.Headers.Append(\"Content-Type\", \"text/csv\"); }1   2 <p>3</p>",
        "@{ Response.Headers.Append(\"Content-Type\", \"text/csv\"); }1 2 <p>3</p>")]
    [InlineData(
        "@{ Response.ContentType = MediaTypeNames.Text.Plain; }1   2 <p>3</p>",
        "@{ Response.ContentType = MediaTypeNames.Text.Plain; }1 2 <p>3</p>")]
    [InlineData(
        "@{ var b = Context.Response; b.ContentType = \"text/csv\"; }1   2 <p>3</p>",
        "@{ var b = Context.Response; b.ContentType = \"text/csv\"; }1 2 <p>3</p>")]
    // They stand for several.
    [InlineData(
        "<b :=\"a\" id=\"b\">1</b>",
        "<b id=\"b\" :=\"a\">1</b>")]
    [InlineData(
        "<b v-bind.prop=\"a\" id=\"b\">1</b>",
        "<b id=\"b\" v-bind.prop=\"a\">1</b>")]
    // A table that floats, or stands in a sentence.
    [InlineData(
        "1<table align=\"left\"></table>2",
        "1<table align=\"left\"></table> 2")]
    [InlineData(
        "1<table align=\"@a\"></table>2",
        "1 <table align=\"@a\"></table>2")]
    [InlineData(
        "1<table style=\"display:inline\"><tr></tr></table>2",
        "1<table style=\"display:inline\"> <tr></tr></table>2")]
    [InlineData(
        "<p contenteditable=\"plaintext-only\">1  2</p>",
        "<p contenteditable=\"plaintext-only\">1 2</p>")]
    [InlineData(
        "<p style=\"-webkit-user-modify:read-write-plaintext-only\">1  2</p>",
        "<p style=\"-webkit-user-modify:read-write-plaintext-only\">1 2</p>")]
    [InlineData(
        "@Html.Raw(\"<p style='white-space:pre'>\")1  2",
        "@Html.Raw(\"<p style='white-space:pre'>\")1 2")]
    // A `<wbr>` and the names of U+200B are that character.
    [InlineData(
        "<p>1<wbr> 2</p>",
        "<p>1<wbr>\n2</p>")]
    [InlineData(
        "<p>1 <wbr>2</p>",
        "<p>1\n<wbr>2</p>")]
    [InlineData(
        "<p>1&#8203; 2</p>",
        "<p>1&#8203;\n2</p>")]
    [InlineData(
        "<p>1 &#x200b;2</p>",
        "<p>1\n&#x200b;2</p>")]
    [InlineData(
        "<p>1&ZeroWidthSpace; @a</p>",
        "<p>1&ZeroWidthSpace;\n@a</p>")]
    // A browser drops a line break between two characters of Chinese and shows a space.
    [InlineData(
        "<p>日 <b>本</b></p>",
        "<p>日\n<b>本</b></p>")]
    [InlineData(
        "<p>日\n本</p>",
        "<p>日 本</p>")]
    [InlineData(
        "<p>1​\n<b>2</b></p>",
        "<p>1​ <b>2</b></p>")]
    public void AChangedPageIsNoticed(
        string before,
        string after)
        => Assert.NotNull(
            Difference(
                after,
                before));

    [Fact]
    public void TheOrderOfAttributesCountsWithoutTheRewrite()
        => Assert.NotNull(
            Difference(
                after: "<b class=\"b\" title=\"a\">1</b>",
                before: "<b title=\"a\" class=\"b\">1</b>",
                sortAttributes: false));

    [Theory]
    [InlineData(
        "<b>1</b> <i>2</i>",
        "<b>1</b>\n\n    <i>2</i>")]
    [InlineData(
        "<b>  1\t2 </b>",
        "<b>\n  1 2\n</b>")]
    // The browser starts a line for a block element, whatever is written there.
    [InlineData(
        "<ul><li>1</li><li>2</li></ul>",
        "<ul>\n  <li>1</li>\n  <li>\n    2\n  </li>\n</ul>")]
    [InlineData(
        "1<div>2</div>3",
        "1\n<div>2</div>\n3")]
    [InlineData(
        "<p><b>1</b><i>2</i></p>",
        "<p>\n  <b>1</b><i>2</i>\n</p>")]
    [InlineData(
        "<br><input name=\"a\">",
        "<br /><input\n  name=\"a\" />")]
    [InlineData(
        "<b title=\"a\" class=\"b\">1</b>",
        "<b\n  class=\"b\"\n  title=\"a\">1</b>")]
    [InlineData(
        "@if (a) { <b>1</b> }",
        "@if (a)\n{\n  <b>1</b>\n}")]
    [InlineData(
        "@if (a) { A(); }",
        "@if (a)\n{\n  A();\n}")]
    [InlineData(
        "@Model.A.B",
        "@(Model\n  .A\n  .B)")]
    [InlineData(
        "@await A.B.C()",
        "@(await A\n  .B\n  .C())")]
    [InlineData(
        "@Html.Raw(1, 2)",
        "@Html.Raw(\n  1,\n  2)")]
    [InlineData(
        "@model A\n@using C\n@using B\n",
        "@using B\n@using C\n@model A\n")]
    [InlineData(
        "@section A { <b>1</b> }",
        "@section A\n{\n  <b>1</b>\n}")]
    [InlineData(
        "@functions { int A; }",
        "@functions\n{\n  int A;\n}")]
    [InlineData(
        "<b title=\"a\"id=\"b\">1</b>",
        "<b\n  id=\"b\"\n  title=\"a\">1</b>")]
    [InlineData(
        "<b title=\"@a\" id=\"@b\">1</b>",
        "<b\n  id=\"@b\"\n  title=\"@a\">1</b>")]
    [InlineData(
        "<b title=\"@nameof(A)\" id=\"@b\">1</b>",
        "<b\n  id=\"@b\"\n  title=\"@nameof(A)\">1</b>")]
    [InlineData(
        "<b title=\"@a()\" id=\"b\">1</b>",
        "<b\n  id=\"b\"\n  title=\"@a()\">1</b>")]
    [InlineData(
        "<h@(level)>1</h@(level)>\n2",
        "<h@(level)>1</h@(level)>\n\n2")]
    // The indent of a statement is not output, nor is whitespace beside an expression in C#.
    [InlineData(
        "<b>1</b>\n@if (a) { <i>2</i> }\n",
        "<b>1</b>\n    @if (a) { <i>2</i> }\n")]
    [InlineData(
        "@if (a) {@b}",
        "@if (a)\n{\n  @b\n}")]
    [InlineData(
        "@if (a)\n{\n<p>1</p>\n}\n",
        "@if (a)\n{\n  <p>1</p>\n}\n")]
    [InlineData(
        "@switch (a) { case B: <i>1</i> break; case A: <i>2</i> break; }",
        "@switch (a)\n{\n  case B:\n    <i>1</i>\n\n    break;\n  case A:\n    <i>2</i>\n\n    break;\n}")]
    [InlineData(
        "A: *\n@if (a) { B(); }\nC: 1\n",
        "A: *\n@if (a)\n{\n  B();\n}\nC: 1\n")]
    // Where none of that is the case.
    [InlineData(
        "<input value=\"@a\">",
        "<input value=\"@a\"/>")]
    [InlineData(
        "<input value=a>",
        "<input value=\"a\"/>")]
    [InlineData(
        "<input value=@a>",
        "<input value=\"@a\"/>")]
    [InlineData(
        "<input value=@Model[\"a\"] />",
        "<input value=\"@Model[\"a\"]\"/>")]
    [InlineData(
        "<a href=/b/ />",
        "<a href=\"/b/\"/>")]
    [InlineData(
        "<input value=a id=\"b\" />",
        "<input id=\"b\" value=\"a\"/>")]
    [InlineData(
        "<input class=\"b\" value=@a />",
        "<input class=\"b\" value=\"@a\"/>")]
    [InlineData(
        "<a href=@b >1</a>",
        "<a href=@b>1</a>")]
    [InlineData(
        "<input value=@a class=\"b\" disabled />",
        "<input value=@a class=\"b\" disabled/>")]
    [InlineData(
        "<br /><input disabled />",
        "<br/><input disabled/>")]
    [InlineData(
        "<input class=\"b\" @(a ? \"checked\" : \"\") />",
        "<input class=\"b\" @(a ? \"checked\" : \"\")/>")]
    [InlineData(
        "<input class=\"b\" @Html.Raw(\"a=\\\"5\\\"\") />",
        "<input class=\"b\" @Html.Raw(\"a=\\\"5\\\"\")/>")]
    [InlineData(
        "<input class=\"b\" @(a ? \"checked\" : \"\")>",
        "<input class=\"b\" @(a ? \"checked\" : \"\") />")]
    [InlineData(
        "<option value=\"\">1  2</option>",
        "<option value=\"\">\n  1 2\n</option>")]
    [InlineData(
        "<p>\n  <https://a.b/c>\n  1</p>",
        "<p>\n  <https://a.b/c> 1</p>")]
    [InlineData(
        "<div style=\"white-space: normal\">1  2</div>",
        "<div style=\"white-space: normal\">\n  1 2\n</div>")]
    [InlineData(
        "<div style=\"width: @a\">1  2</div>",
        "<div style=\"width: @a\">\n  1 2\n</div>")]
    [InlineData(
        "<div style=\"@(a ? $\"width: {b}%\" : null)\">1  2</div>",
        "<div style=\"@(a ? $\"width: {b}%\" : null)\">\n  1 2\n</div>")]
    [InlineData(
        "<div style=\"display: flex\">1  2</div>",
        "<div style=\"display: flex\">\n  1 2\n</div>")]
    [InlineData(
        "<dialog>1</dialog>",
        "<dialog>\n  1\n</dialog>")]
    [InlineData(
        "<svg><path d=\"a\" /></svg><p>1</p>",
        "<svg><path d=\"a\" /></svg>\n<p>1</p>")]
    [InlineData(
        "<p>日 1\n<b>本</b></p>",
        "<p>日\n1 <b>本</b></p>")]
    [InlineData(
        "<html xmlns=\"http://www.w3.org/1999/xhtml\"><p>1</p></html>",
        "<html xmlns=\"http://www.w3.org/1999/xhtml\">\n<p>1</p>\n</html>")]
    // Beside a block element, a `<br>` and text a line break is no other gap to Vue.
    [InlineData(
        "<b v-if=\"a\">1</b> <p>2</p>",
        "<b v-if=\"a\">1</b>\n<p>2</p>")]
    [InlineData(
        "<b v-if=\"a\">1</b> <br> <i>2</i>",
        "<b v-if=\"a\">1</b>\n<br>\n<i>2</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> 2 <i>3</i>",
        "<b v-if=\"a\">1</b>\n2\n<i>3</i>")]
    [InlineData(
        "<b v-if=\"a\">1</b> @if (a) {\n<i>2</i>\n}",
        "<b v-if=\"a\">1</b> @if (a)\n{\n  <i>2</i>\n}")]
    [InlineData(
        "<b> <i v-if=\"a\">1</i> </b>",
        "<b>\n<i v-if=\"a\">1</i>\n</b>")]
    [InlineData(
        "<p>{{ a  b</p><p>1 }}</p>",
        "<p>{{ a b</p><p>1 }}</p>")]
    [InlineData(
        "@{ Response.ContentType = \"text/html\"; }1  2 <p>3</p>",
        "@{ Response.ContentType = \"text/html\"; }1 2 <p>3</p>")]
    [InlineData(
        "@{ var a = new B { ContentType = \"image/png\" }; }1  2 <p>3</p>",
        "@{ var a = new B { ContentType = \"image/png\" }; }1 2 <p>3</p>")]
    [InlineData(
        "1<table align=\"center\"></table>2",
        "1\n<table align=\"center\"></table>\n2")]
    [InlineData(
        "<p>1<wbr>2 3</p>",
        "<p>1<wbr>2\n3</p>")]
    [InlineData(
        "<vc:a></vc:a><br>",
        "<vc:a></vc:a><br />")]
    public void WhatTheLayoutMayChangeIsNone(
        string before,
        string after)
        => Assert.Null(
            Difference(
                after,
                before));

    private static ViewDifference? Difference(
        string after,
        string before,
        bool sortAttributes = true)
    {
        TokenPieces pieces
            = new();

        return ViewSignature.Differences(
            ViewSignature.Read(
                ViewParser.Parse(before)
                    .Root,
                before,
                pieces),
            ViewSignature.Read(
                ViewParser.Parse(after)
                    .Root,
                after,
                pieces),
            sortAttributes)
            .FirstOrDefault();
    }
}
