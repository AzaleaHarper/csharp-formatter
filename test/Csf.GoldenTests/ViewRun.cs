using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Csf.GoldenTests;

/// <summary>
/// Runs views as a site does, compiled by Razor's own compiler, and says what a browser makes of
/// the text they write. Nothing in it is csf's: neither the reader of views nor the rules for
/// whitespace.
/// </summary>
internal static partial class ViewRun
{
    // What a view's class derives from, with values that are not the same in each state.
    private const string Page
        = """
        using System;
        using System.Collections.Generic;
        using System.Text;
        using System.Threading.Tasks;

        namespace Microsoft.AspNetCore.Mvc.Razor
        {
            public class Model
            {
                public int Count = 3;
                public string Name = "n m";
                public string X = "5";
            }

            public class Form : IDisposable
            {
                public PageBase Page;
                public void Dispose() => Page.WriteLiteral("</form>");
            }

            public class Html
            {
                public PageBase Page;

                public Form BeginForm()
                {
                    Page.WriteLiteral("<form>");
                    return new Form { Page = Page };
                }

                public string Raw(string text) => text;
                public void RenderPartial(string name) => Page.WriteLiteral("$");
            }

            public abstract class PageBase
            {
                private int _calls;
                private int _parts;
                private string _name = "", _prefix = "", _suffix = "";
                public bool a, b, k;
                public Html Html;
                public int i = 2;
                public List<int> L = new();
                public string E = "", N, Layout, X = "5", total = "7";
                public string S => a ? "white-space: pre" : b ? "display: inline" : "";
                public Model Model = new();
                public StringBuilder Out = new(), Sections = new();
                public Dictionary<string, object> ViewData = new();

                public PageBase() => Html = new Html { Page = this };

                public abstract Task ExecuteAsync();
                public string Get(string text) => text;
                public string Next() => (++_calls).ToString();
                public void Write(object value) => Out.Append(value);
                public void WriteLiteral(object value) => Out.Append(value);

                public void BeginWriteAttribute(
                    string name, string prefix, int prefixAt, string suffix, int suffixAt, int count)
                {
                    _name = name;
                    _parts = count;
                    _prefix = prefix;
                    _suffix = suffix;
                    if (count != 1) Out.Append(prefix);
                }

                // As ASP.NET does it: a value that is null or false on its own takes the
                // attribute with it, and one that is true is the name.
                public void WriteAttributeValue(
                    string prefix, int prefixAt, object value, int valueAt, int length, bool isLiteral)
                {
                    if (_parts == 1)
                    {
                        if (value is null or false)
                        {
                            _suffix = "";
                            return;
                        }

                        Out.Append(_prefix);
                    }

                    Out.Append(prefix).Append(value is true ? _name : value);
                }

                public void EndWriteAttribute() => Out.Append(_suffix);

                public void DefineSection(string name, Func<Task> write)
                {
                    var page = Out;
                    Out = new();
                    write().GetAwaiter().GetResult();
                    Sections.Append("<hr>").Append(Out).Append("<hr>");
                    Out = page;
                }

                public string Run(int state)
                {
                    a = (state & 1) > 0;
                    b = (state & 2) > 0;
                    k = (state & 4) > 0;

                    if ((state & 8) > 0)
                    {
                        L.Add(1);
                        L.Add(2);
                    }

                    ExecuteAsync().GetAwaiter().GetResult();
                    return Out.ToString() + Sections;
                }
            }

            public abstract class RazorPage<T> : PageBase { }
        }
        """;

    private const int States
        = 16;

    /// <summary>
    /// The view with quotes around the C# that is a value in front of a tag's end. Without them
    /// the end is a part of the value where the C# writes nothing: the one change of a page csf
    /// makes on purpose (spec § 13).
    /// </summary>
    public static string AsMeant(
        string view)
        => EmptyValueRegex()
            .Replace(
                view,
                "$1\"@E\"/>");

    [GeneratedRegex(
        "(<(?:input|my-tag) (?:id=\"b\" )?value=)@E(?: ?/>|(?<=<input [^<>]*)>)")]
    private static partial Regex EmptyValueRegex();

    // One space for a run of whitespace, none beside a block element, and where an element keeps
    // its whitespace every character; a tag's attributes one by one, whatever separates them.
    public static string Display(
        string html)
    {
        StringBuilder text
            = new();

        List<Shown> open
            = [];

        var isBehindBlock
            = false;

        var isGap
            = false;

        void Put(
            string part,
            bool isBlock,
            bool isBlockBehind)
        {
            if (isGap
                && !isBlock
                && !(isBehindBlock
                    && text.Length > 0))
            {
                text.Append(' ');
            }

            text.Append(part);

            isBehindBlock
                = isBlockBehind;

            isGap
                = false;
        }

        for (var position = 0;
             position < html.Length;)
        {
            if (html[position] is ' '
                or '\n'
                or '\t')
            {
                if (open
                    .FindLast(static element => element.IsKept is not null)
                    .IsKept
                    == true)
                {
                    text.Append(html[position]);
                }
                else
                {
                    isGap
                        = true;
                }

                position++;

                continue;
            }

            var part
                = PartRegex()
                    .Match(
                        html,
                        position);

            position
                += part.Length;

            var name
                = part
                    .Groups["name"]
                    .Value
                    .ToUpperInvariant();

            if (name.Length == 0)
            {
                Put(
                    part.Value,
                    isBlock: false,
                    isBlockBehind: false);

                continue;
            }

            var isEnd
                = part
                    .Groups["end"]
                    .Length
                > 0;

            List<string> attributes
                =
                [
                    ..Attributes(
                        part
                            .Groups["rest"]
                            .Value,
                        name),
                ];

            var element
                = isEnd
                ? Closed(
                    name,
                    open)
                : ShownAs(
                    attributes,
                    name);

            Put(
                $"<{part.Groups["end"].Value}{part.Groups["name"].Value} {string.Join('|', attributes)}>",
                isEnd
                    ? element.IsBlockInside
                    : element.IsBlock,
                isEnd
                    || VoidRegex()
                        .IsMatch(name)
                    ? element.IsBlock
                    : element.IsBlockInside);

            if (isEnd
                || part
                    .Groups["rest"]
                    .Value
                    .EndsWith('/')
                || VoidRegex()
                    .IsMatch(name))
            {
                continue;
            }

            open.Add(element);

            // Of an option without a value a site compares the text it is written with.
            if (!(name is "PRE"
                or "TEXTAREA"
                or "SCRIPT"
                or "STYLE"
                or "IFRAME")
                && (name != "OPTION"
                    || attributes.Exists(
                        static attribute => attribute.Contains(
                            "value",
                            StringComparison.Ordinal))))
            {
                continue;
            }

            var end
                = html.IndexOf(
                    $"</{name}",
                    position,
                    StringComparison.OrdinalIgnoreCase);

            text
                .Append('{')
                .Append(
                    html[
                        position..(end < 0
                            ? html.Length
                            : end)])
                .Append('}');

            position
                = end < 0
                ? html.Length
                : end;
        }

        return isGap && !isBehindBlock
            ? $"{text} "
            : text.ToString();
    }

    // A comment, a tag, or a run of text up to one of those or whitespace.
    [GeneratedRegex(
        """\G(<!--.*?(-->|$)|<(?<end>/?)(?<name>[a-zA-Z][^\s/>]*)(?<rest>([^>"']|"[^"]*"|'[^']*')*)>|.[^\s<]*)""",
        RegexOptions.Singleline)]
    private static partial Regex PartRegex();

    // The `/` of `<br />` is none, and that of `<my-tag />` and `<a href=/b/>` is.
    private static IEnumerable<string> Attributes(
        string text,
        string tag)
        => AttributeRegex()
            .Matches(text)
            .Select(
                static attribute => $"{attribute.Groups["name"].Value}{(attribute.Groups["value"].Success ? $"={attribute.Groups["value"].Value.Trim('"', '\'')}" : "")}")
            .Where(
                attribute => attribute != "/"
                    || !VoidRegex()
                        .IsMatch(tag))
            .Order(StringComparer.Ordinal);

    [GeneratedRegex(
        """(?<name>[^\s=/]+|/(?!$)|/$)(\s*=\s*(?<value>"[^"]*"|'[^']*'|\S+))?""")]
    private static partial Regex AttributeRegex();

    [GeneratedRegex("^(BR|HR|IMG|INPUT|LINK)$")]
    private static partial Regex VoidRegex();

    private static Shown Closed(
        string name,
        List<Shown> open)
    {
        var index
            = open.FindLastIndex(
                element => element.Name == name);

        // Without its start tag it shows nothing.
        if (index < 0)
        {
            return ShownAs(
                [],
                name);
        }

        var element
            = open[index];

        open.RemoveRange(
            index,
            open.Count - index);

        return element;
    }

    private static Shown ShownAs(
        List<string> attributes,
        string name)
    {
        var style
            = attributes.Find(
                static attribute => attribute.StartsWith(
                    "style=",
                    StringComparison.Ordinal))
            ?? "";

        var isInLine
            = !style.Contains(
                "float",
                StringComparison.Ordinal)
            && !style.Contains(
                "display",
                StringComparison.Ordinal)
            && !attributes.Exists(
                static attribute => attribute is "hidden" or "popover")
            && name != "DIALOG";

        return new Shown(
            name,
            BlockRegex()
                .IsMatch(name)
                && isInLine,
            BlockRegex()
                .IsMatch(name)
                && !style.Contains(
                    "display",
                    StringComparison.Ordinal),
            style.Contains(
                "white-space: normal",
                StringComparison.Ordinal)
                ? false
                : style.Contains(
                    "white-space",
                    StringComparison.Ordinal)
                    || attributes.Contains("xml:space=preserve")
                    ? true
                    : null);
    }

    [GeneratedRegex("^(DIALOG|DIV|HR|LI|OPTION|P|SECTION|TD|UL|FORM)$")]
    private static partial Regex BlockRegex();

    /// <summary>
    /// What a browser makes of each view in each state, by the view's place; nothing for a view
    /// that is no valid C#.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<string>> Displayed(
        IReadOnlyList<string> views)
        => Written(views)
            .ToDictionary(
                static view => view.Key,
                view => DisplayOf(
                    view.Value,
                    views[view.Key]));

    // Whether the page is HTML is not the same as whether one state of it holds a tag.
    private static IReadOnlyList<string> DisplayOf(
        IReadOnlyList<string> written,
        string view)
    {
        var isHtml
            = !view.Contains(
                "<?xml",
                StringComparison.Ordinal)
            && (view.Contains(
                "@:</",
                StringComparison.Ordinal)
                || written.Any(
                    static text => AnyTagRegex()
                        .IsMatch(text))
                || AnyTagRegex()
                    .IsMatch(
                        view.Replace(
                            "text>",
                            ">",
                            StringComparison.Ordinal)));

        return
            [
                ..written.Select(
                    text => isHtml
                        ? Display(text)
                        : text
                            .Trim()
                            .Length
                            == 0
                            ? ""
                            : text),
            ];
    }

    // Of the names in the tests' views those a browser knows.
    [GeneratedRegex(
        """</?(a|b|br|button|dialog|div|form|h[1-6]|hr|i|iframe|img|input|label|li|link|option|p|pre|script|section|span|style|td|textarea|ul|[a-z]+-[a-z]+|h@\(\w+\))[\s/>]""",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnyTagRegex();

    /// <summary>What the compiled views write in each state.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<string>> Written(
        IReadOnlyList<string> views)
    {
        ConcurrentBag<SyntaxTree> trees
            =
            [
                CSharpSyntaxTree.ParseText(Page),
            ];

        Parallel.For(
            0,
            views.Count,
            index =>
            {
                if (CodeOf(
                    index,
                    views[index]) is { } code)
                {
                    trees.Add(
                        CSharpSyntaxTree.ParseText(
                            code,
                            path: $"View{index}"));
                }
            });

        var assembly
            = Load(
                [
                    ..trees,
                ]);

        Dictionary<int, IReadOnlyList<string>> written
            = [];

        for (var index = 0;
             index < views.Count;
             index++)
        {
            if (assembly.GetType(
                $"AspNetCoreGeneratedDocument.View{index}") is not { } view)
            {
                continue;
            }

            written.Add(
                index,
                [
                    ..Enumerable.Range(
                        0,
                        States)
                        .Select(
                            state => (string)view
                                .GetMethod("Run")!
                                .Invoke(
                                    Activator.CreateInstance(view),
                                    [
                                        state,
                                    ])!),
                ]);
        }

        return written;
    }

    // Null when Razor cannot read the view.
    private static string? CodeOf(
        int index,
        string view)
    {
        try
        {
            return ClassRegex()
                .Replace(
                    ModelRegex()
                        .Replace(
                            AssemblyAttributeRegex()
                                .Replace(
                                    RazorCompiler.Compile(view),
                                    ""),
                            "RazorPage<object>"),
                    $"public sealed class View{index} : ");
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"internal sealed class \w+ : ")]
    private static partial Regex ClassRegex();

    [GeneratedRegex(@"RazorPage<[^{>]*>")]
    private static partial Regex ModelRegex();

    [GeneratedRegex(
        @"^\s*(#.*$|\[(assembly:)?\s*global::[^\]]*\])",
        RegexOptions.Multiline)]
    private static partial Regex AssemblyAttributeRegex();

    // The views that compile, in one assembly.
    private static Assembly Load(
        IReadOnlyList<SyntaxTree> trees)
    {
        var compilation
            = CSharpCompilation.Create(
                "views",
                trees,
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                    .Split(Path.PathSeparator)
                    .Where(
                        static path => Path.GetFileName(path)
                            .StartsWith(
                                "System",
                                StringComparison.Ordinal))
                    .Select(
                        static path => MetadataReference.CreateFromFile(path)),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary));

        var broken
            = compilation
                .GetDiagnostics()
                .Where(
                    static diagnostic => diagnostic.Severity
                        == DiagnosticSeverity.Error)
                .Select(
                    static diagnostic => diagnostic
                        .Location
                        .SourceTree!)
                .ToHashSet();

        using MemoryStream stream = new();

        var emitted
            = compilation
                .RemoveSyntaxTrees(broken)
                .Emit(stream);

        return emitted.Success
            ? Assembly.Load(stream.ToArray())
            : throw new InvalidOperationException(
                string.Join(
                    '\n',
                    emitted.Diagnostics));
    }

    // How a browser shows an element: whether a line starts and ends with it, whether one does
    // with its content, and whether that keeps its whitespace, null for as around it.
    private readonly record struct Shown(
        string Name,
        bool IsBlock,
        bool IsBlockInside,
        bool? IsKept);
}
