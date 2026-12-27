using Csf.Daemon;
using Csf.Domain;
using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A Razor view calls the project's code, and csf rewrites no view: a signature one could call
/// keeps its parameter order (spec § 12). Its two arguments of one type would otherwise compile
/// the wrong way round.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class RazorViewCallerTests
    : IDisposable
{
    private const string Library
        = """
        namespace Shop;

        public static class Labels
        {
            public static string Between(string to, string from) => from + to;

            public static string Plain(string width, string height) => height + width;

            private static string Hide(string to, string from) => from + to;

            public static string Hidden => Hide("a", "b");
        }

        public static class Policies
        {
            public const string Between = "between";
        }

        public abstract class ComponentBase { }

        public class PageBase : ComponentBase
        {
            protected string Pick(string to, string from) => from + to;
        }

        public class Box
        {
            public Box(int width, int depth) { }

            public int this[int row, int column] => row - column;
        }

        public class Bag : System.Collections.IEnumerable
        {
            public void Add(int size, int count) { }

            public System.Collections.IEnumerator GetEnumerator() => null!;
        }
        """;

    private readonly string _outside
        = Directory.CreateTempSubdirectory("csf-views-")
            .FullName;

    static RazorViewCallerTests()
        => RunConsole.Install();

    public RazorViewCallerTests()
    {
        Write(
            "Shop.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>""");

        Write(
            "Aliases.cs",
            "global using Crate = Shop.Box;\n");

        Write(
            "Library.cs",
            Library);
    }

    private string _root
        => Path.Combine(
            _outside,
            "Shop");

    [Theory]
    // An argument C# alone cannot read: nothing says how many there are.
    [InlineData(
        "Tag.razor",
        "@Labels.Between(@<b>a</b>, \"b\")",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Tag.razor",
        "<Menu OnPick=\"@Labels.Between\" />",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Tag.razor",
        "@inherits PageBase\n@Pick(\"a\", \"b\")",
        "Pick(string to, string from)",
        "PageBase.Pick")]
    [InlineData(
        "Tag.razor",
        "@inherits PageBase\n<Menu OnPick=\"Pick\" />",
        "Pick(string to, string from)",
        "PageBase.Pick")]
    [InlineData(
        "Tag.razor",
        "@using static Shop.Labels\n@Between(\"a\", \"b\")",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Index.cshtml",
        "@Labels.Between(\"a\", \"b\")",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Tag.razor",
        "<p title=\"@Labels.Between(\"a\", \"b\")\"></p>",
        "Between(string to, string from)",
        "Labels.Between")]
    // What stands before the call opens no literal, comment or directive that would hide it.
    [InlineData(
        "Index.cshtml",
        "<p>It's @Labels.Between(\"\", \"\")</p>",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Index.cshtml",
        "<a href=\"https://example.org\">@Labels.Between(a, b)</a>",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Index.cshtml",
        "#if you like: @Labels.Between(a, b)",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Tag.razor",
        "@code { Func<string, string, string> _f = Labels.Between; }",
        "Between(string to, string from)",
        "Labels.Between")]
    [InlineData(
        "Tag.razor",
        "@code { Box _box = new Box(1, 2); }",
        "Box(int width, int depth)",
        "new Box")]
    [InlineData(
        "Tag.razor",
        "@code { Box _box = new(1, 2); }",
        "Box(int width, int depth)",
        "new Box")]
    [InlineData(
        "Tag.razor",
        "@code { object _box = new Crate(1, 2); }",
        "Box(int width, int depth)",
        "new Box")]
    [InlineData(
        "Index.cshtml",
        "@Model.Box[1, 2]",
        "this[int row, int column]",
        "Box[]")]
    [InlineData(
        "Tag.razor",
        "@code { Bag _bag = new() { { 1, 2 } }; }",
        "Add(int size, int count)",
        "Bag.Add")]
    public async Task A_Signature_A_View_Could_Call_Keeps_Its_Order(
        string view,
        string text,
        string signature,
        string member)
    {
        Write(
            $"Views/{view}",
            text);

        var result
            = await RunAsync();

        Assert.Contains(
            signature,
            Output(result));

        Assert.Contains(
            new KeptForView(
                member,
                Path.Combine(
                    _root,
                    "Views",
                    view)),
            result.KeptForViews);

        // Nothing here mentions it: the reorder goes on.
        Assert.Contains(
            "Plain(string height, string width)",
            Output(result));
    }

    [Theory]
    [InlineData(
        "",
        "Between(string from, string to)")]
    [InlineData(
        "<ItemGroup><ProjectReference Include=\"../Shop/Shop.csproj\" /></ItemGroup>",
        "Between(string to, string from)")]
    public async Task A_View_Of_Another_Project_Holds_What_That_Project_References(
        string reference,
        string signature)
    {
        Write(
            "../Site/Site.csproj",
            $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>{reference}</Project>""");

        Write(
            "../Site/Page.cs",
            "namespace Site;\n\npublic class Page { }\n");

        Write(
            "../Site/Index.cshtml",
            "@Labels.Between(\"a\", \"b\")");

        Write(
            "../All.slnx",
            """<Solution><Project Path="Shop/Shop.csproj" /><Project Path="Site/Site.csproj" /></Solution>""");

        Assert.Contains(
            signature,
            Output(await RunAsync()));
    }

    // The analysis a warm session keeps depends on the views too.
    [Fact]
    public async Task A_Warm_Session_Sees_An_Edited_An_Added_And_A_Removed_View()
    {
        using WorkspaceSession session
            = new(
                Path.Combine(
                    _root,
                    "Shop.csproj"),
                [
                    Path.Combine(
                        _root,
                        "Library.cs"),
                ]);

        SessionLoader loader
            = new(session);

        Write(
            "Views/Index.cshtml",
            "<p></p>");

        Assert.Contains(
            "Between(string from, string to)",
            Output(
                await RunAsync(loader)));

        Write(
            "Views/Index.cshtml",
            "<p>@Labels.Between(\"a\", \"b\")</p>");

        Assert.Contains(
            "Between(string to, string from)",
            Output(
                await RunAsync(loader)));

        // An edited view costs no second load of the projects.
        Assert.Equal(
            WorkspaceUse.Refreshed,
            loader
                .Last!
                .Use);

        File.Delete(
            Path.Combine(
                _root,
                "Views/Index.cshtml"));

        Assert.Contains(
            "Between(string from, string to)",
            Output(
                await RunAsync(loader)));

        Write(
            "Views/Other.razor",
            "@Labels.Between(\"a\", \"b\")");

        Assert.Contains(
            "Between(string to, string from)",
            Output(
                await RunAsync(loader)));
    }

    public void Dispose()
        => Directory.Delete(
            _outside,
            recursive: true);

    [Fact]
    public void The_Line_Names_Five_And_Counts_The_Rest()
    {
        // Nothing here touches the disk; under the temp folder the path is a full one on Windows too.
        var work
            = Path.Combine(
                Path.GetTempPath(),
                "csf-view-line");

        var kept
            = Enumerable.Range(
                1,
                7)
                .Select(
                    number => new KeptForView(
                        $"Labels.M{number}",
                        Path.Combine(
                            work,
                            $"V{number}.razor")))
                .ToList();

        Assert.Equal(
            "csf: kept the parameter order of 7 signature(s) that a Razor view may call, since csf does not rewrite views: Labels.M1 (V1.razor), Labels.M2 (V2.razor), Labels.M3 (V3.razor), Labels.M4 (V4.razor), Labels.M5 (V5.razor) and 2 more",
            Program.KeptForViewsLine(
                kept,
                ShownPaths.For(
                    [
                        ".",
                    ],
                    work)));
    }

    [Theory]
    [InlineData(
        "Views/Index.cshtml",
        "<p>Between. A new box (small)</p><script>var a = [{ b: 1 }, { c: 2 }];</script>")]
    [InlineData(
        "Views/Index.cshtml",
        "<button title=\"Between\">Between</button> Pick (one)")]
    [InlineData(
        "Views/Index.cshtml",
        "@Url.Action(nameof(Labels.Between))")]
    // Too few or too many arguments for it, or each with its name.
    [InlineData(
        "Views/Index.cshtml",
        "@TempData.Between(\"a, b\") @x.Between(a, \")\", c)")]
    [InlineData(
        "Views/Index.cshtml",
        "@Labels.Between(to: a, from: b)")]
    // Another type's constant.
    [InlineData(
        "Views/Index.cshtml",
        "<a policy=\"@Policies.Between\"></a>")]
    [InlineData(
        "Views/Index.cshtml",
        "@Labels.Between() @Labels.Between<string>()")]
    [InlineData(
        "Views/Index.cshtml",
        "@Labels.Hide(\"a\", \"b\")")]
    [InlineData(
        "obj/Index.cshtml",
        "@Labels.Between(\"a\", \"b\")")]
    [InlineData(
        "Views/Index.txt",
        "@Labels.Between(\"a\", \"b\")")]
    public async Task What_No_View_Calls_Is_Sorted(
        string view,
        string text)
    {
        Write(
            view,
            text);

        var result
            = await RunAsync();

        Assert.Contains(
            "Between(string from, string to)",
            Output(result));

        Assert.Contains(
            "Add(int count, int size)",
            Output(result));

        Assert.Contains(
            "Hide(string from, string to)",
            Output(result));

        Assert.DoesNotContain(
            result.KeptForViews,
            kept => kept.Member is "Labels.Between" or "Bag.Add");
    }

    private void Write(
        string name,
        string text)
    {
        var path
            = Path.Combine(
                _root,
                name);

        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            text);
    }

    private async Task<ParameterReorderPrePass.PrePassResult> RunAsync(
        IWorkspaceLoader? loader = null)
    {
        if (loader is not null)
        {
            return await ParameterReorderPrePass.RunAsync(
                [
                    Path.Combine(
                        _root,
                        "Library.cs"),
                ],
                memberReorderEnabled: false,
                parameterReorder: ParameterReorderMode.All,
                loader);
        }

        using WorkspaceSession session
            = new(
                Path.Combine(
                    _root,
                    "Shop.csproj"),
                [
                    Path.Combine(
                        _root,
                        "Library.cs"),
                ]);

        return await RunAsync(
            new SessionLoader(session));
    }

    private string Output(
        ParameterReorderPrePass.PrePassResult result)
        => result.InScope[
            Path.Combine(
                _root,
                "Library.cs")];
}
