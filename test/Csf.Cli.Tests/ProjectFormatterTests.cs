using System.Text;
using Csf.Domain;
using Csf.ProjectFiles;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The layout of a project file (spec § 16) and the check of its result. That the check lets
/// no loss through is tested on its own: a file is changed by hand in one place, as a wrong
/// layout would change it, and the check has to refuse it.
/// </summary>
public sealed class ProjectFormatterTests
{
    private const string Plain
        = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup Condition="'$(A)' == 'b'">
            <Suffix>beta</Suffix>
            <Label>$(Suffix)-1</Label>
          </PropertyGroup>

          <!-- packages -->
          <ItemGroup>
            <PackageReference Include="B" Version="1.0.0"/>
            <PackageReference Include="A" Version="2.0.0"/>
          </ItemGroup>

          <ItemGroup>
            <Compile Remove="Old/**"/>
            <Compile Include="Old/Kept.cs"/>
          </ItemGroup>
        </Project>

        """;

    // Projects made by chance: whatever stands where, the result passes the check and a second
    // run changes nothing.
    [Fact]
    public void Any_Project_Comes_Out_The_Same_And_Stays()
    {
        for (var seed = 0;
             seed < 3_000;
             seed++)
        {
            var text
                = GeneratedProject.Of(seed);

            var formatted
                = Formatted(text);

            Assert.True(
                formatted
                    == Formatted(formatted),
                $"seed {seed} changes again:\n{text}\n---\n{formatted}");
        }
    }

    [Theory]
    // A tag over several lines is joined, however long it gets.
    [InlineData(
        "<Project>\n<Import\n  Project = \"a\"\n  Sdk\n=\n'b' /></Project>",
        "<Project>\n  <Import Project=\"a\" Sdk='b'/>\n</Project>\n")]
    // A line break, a tab and an escape in a value stay.
    [InlineData(
        "<Project><Import Project=\"a\n   b\tc&#xA;&quot;>\" /></Project>",
        "<Project>\n  <Import Project=\"a\n   b\tc&#xA;&quot;>\"/>\n</Project>\n")]
    // One blank line between groups, above the comments of the lower one.
    [InlineData(
        "<Project><PropertyGroup/><!-- a --><!-- b -->\n<ItemGroup/><Target Name=\"t\"/></Project>",
        "<Project>\n  <PropertyGroup/> <!-- a --> <!-- b -->\n\n  <ItemGroup/>\n\n  <Target Name=\"t\"/>\n</Project>\n")]
    [InlineData(
        "<Project><PropertyGroup/>\n<!-- a -->\n<!-- b -->\n<ItemGroup/></Project>",
        "<Project>\n  <PropertyGroup/>\n\n  <!-- a -->\n  <!-- b -->\n  <ItemGroup/>\n</Project>\n")]
    // None between two imports; the author's stays, once.
    [InlineData(
        "<Project><Import Project=\"a\"/><Import Project=\"b\"/>\n\n\n\n<Import Project=\"c\"/></Project>",
        "<Project>\n  <Import Project=\"a\"/>\n  <Import Project=\"b\"/>\n\n  <Import Project=\"c\"/>\n</Project>\n")]
    // The text of an element, blank or not, an empty one, CDATA and what csf does not know.
    [InlineData(
        "<Project><PropertyGroup><A> </A><B></B><C>\n x </C><D><![CDATA[ <y> ]]></D><E><F  a='1' /></E></PropertyGroup><Unknown> <X /> </Unknown></Project>",
        "<Project>\n  <PropertyGroup>\n    <A> </A>\n    <B></B>\n    <C>\n x </C>\n    <D><![CDATA[ <y> ]]></D>\n    <E><F  a='1' /></E>\n  </PropertyGroup>\n  <Unknown> <X /> </Unknown>\n</Project>\n")]
    // A comment's own lines stay, its spaces at the end of one too.
    [InlineData(
        "<Project>\n      <!-- a  \n        b -->\n<PropertyGroup/></Project>",
        "<Project>\n  <!-- a  \n        b -->\n  <PropertyGroup/>\n</Project>\n")]
    [InlineData(
        "<?xml version=\"1.0\"?>\n<?tool on?>\n\n\n<Project/>\n\n<!-- end -->\n\n",
        "<?xml version=\"1.0\"?>\n<?tool on?>\n\n<Project/>\n\n<!-- end -->\n")]
    [InlineData(
        """<Project><ItemGroup xml:space="preserve"> <A  Include="b" /> </ItemGroup></Project>""",
        "<Project>\n  <ItemGroup xml:space=\"preserve\"> <A  Include=\"b\" /> </ItemGroup>\n</Project>\n")]
    [InlineData(
        "<Project><ItemGroup>text <A  Include=\"b\" /></ItemGroup></Project>",
        "<Project>\n  <ItemGroup>text <A  Include=\"b\" /></ItemGroup>\n</Project>\n")]
    public void Lays_Out(
        string input,
        string expected)
    {
        Assert.Equal(
            expected,
            Formatted(input));

        Assert.Equal(
            expected,
            Formatted(expected));
    }

    [Fact]
    public void Leaves_A_File_Alone_That_Nests_Without_End()
    {
        const int Levels
            = 100_000;

        var text
            = $"<Project>{string.Concat(Enumerable.Repeat("<A>", Levels))}{string.Concat(Enumerable.Repeat("</A>", Levels))}</Project>";

        Assert.Contains(
            "levels deep",
            ProjectFormatter.Format(
                sortReferences: true,
                text: text)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "",
        "not XML")]
    [InlineData(
        "key = value\n",
        "not XML")]
    [InlineData(
        "<Foo/>",
        "root element is <Foo>")]
    [InlineData(
        "<m:Project xmlns:m=\"n\"/>",
        "root element is <m:Project>")]
    [InlineData(
        "<?xml version=\"1.0\" encoding=\"iso-8859-1\"?><Project/>",
        "iso-8859-1")]
    [InlineData(
        "<!-- a --><!DOCTYPE Project [<!ENTITY a \"b\">]><Project>&a;</Project>",
        "document type")]
    public void Leaves_Alone(
        string text,
        string reason)
    {
        var formatted
            = ProjectFormatter.Format(
                sortReferences: true,
                text: text);

        Assert.Null(formatted.Text);

        Assert.False(formatted.IsError);

        Assert.Contains(
            reason,
            formatted.Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "<Project>\n  <A>\n</Project>",
        3)]
    [InlineData(
        "<Project>\n<A b=\"1\" b=\"2\"/></Project>",
        2)]
    [InlineData(
        "<Project>\n&nbsp;</Project>",
        2)]
    [InlineData(
        "<Project/>\n<Project/>",
        2)]
    [InlineData(
        "<!-- a",
        1)]
    public void Malformed_Xml_Is_An_Error_With_Its_Line(
        string text,
        int line)
    {
        var formatted
            = ProjectFormatter.Format(
                sortReferences: true,
                text: text);

        Assert.True(formatted.IsError);

        Assert.Equal(
            line,
            formatted.Line);
    }

    [Fact]
    public void Sorts_Nothing_When_The_Rule_Is_Off()
        => Assert.Equal(
            [
                "B",
                "A",
            ],
            Includes(
                Formatted(
                    Plain,
                    sortReferences: false))
                .Take(2));

    [Theory]
    [InlineData(
        "<Project><ItemGroup Condition=\"'$(X)' == ''\">",
        "</ItemGroup></Project>")]
    [InlineData(
        "<Project><Target Name=\"t\"><ItemGroup>",
        "</ItemGroup></Target></Project>")]
    [InlineData(
        "<Project><Choose><When Condition=\"true\"><ItemGroup>",
        "</ItemGroup></When></Choose></Project>")]
    [InlineData(
        "<Project><ItemDefinitionGroup>",
        "</ItemDefinitionGroup></Project>")]
    [InlineData(
        "<Project><ItemGroup xml:space=\"preserve\">",
        "</ItemGroup></Project>")]
    [InlineData(
        "<Solution><ItemGroup>",
        "</ItemGroup></Solution>")]
    public void Sorts_Only_In_A_Plain_Group_Of_The_Project_Itself(
        string before,
        string after)
        => Assert.Equal(
            [
                "B",
                "A",
            ],
            Includes(
                Formatted(
                    $"{before}<PackageReference Include=\"B\"/><PackageReference Include=\"A\"/>{after}")));

    [Theory]
    [InlineData(
        "<PackageReference Include=\"b\"/><PackageReference Include=\"A\"/>",
        "A b")]
    [InlineData(
        "<PackageVersion Include=\"b\"/><PackageVersion Include=\"A\"/>",
        "A b")]
    [InlineData(
        """<ProjectReference Include="..\b\b.csproj"/><ProjectReference Include="../B/a.csproj"/>""",
        "../B/a.csproj ..\\b\\b.csproj")]
    // A longer name behind the shorter one it starts with; a metadata element goes along.
    [InlineData(
        """<PackageReference Include="A.B"><Version>1</Version></PackageReference><PackageReference Include="A"/>""",
        "A A.B")]
    // Each part between blank lines on its own.
    [InlineData(
        "<PackageReference Include=\"D\"/><PackageReference Include=\"C\"/>\n\n<PackageReference Include=\"B\"/><PackageReference Include=\"A\"/>",
        "C D A B")]
    // What makes the order count.
    [InlineData(
        "<Compile Include=\"B\"/><Compile Include=\"A\"/>",
        "B A")]
    [InlineData(
        "<PackageReference Include=\"B\"/><ProjectReference Include=\"A\"/>",
        "B A")]
    [InlineData(
        "<!-- c --><PackageReference Include=\"B\"/><PackageReference Include=\"A\"/>",
        "B A")]
    [InlineData(
        """<PackageReference Include="B"><!-- c --></PackageReference><PackageReference Include="A"/>""",
        "B A")]
    [InlineData(
        "<?c d?><PackageReference Include=\"B\"/><PackageReference Include=\"A\"/>",
        "B A")]
    [InlineData(
        """<PackageReference Include="B"/><PackageReference Include="A" Condition="'$(X)' == ''"/>""",
        "B A")]
    [InlineData(
        """<PackageReference Include="B"><Version Condition="'$(X)' == ''">1</Version></PackageReference><PackageReference Include="A"/>""",
        "B A")]
    [InlineData(
        """<PackageReference Include="B" Exclude="C"/><PackageReference Include="A"/>""",
        "B A")]
    [InlineData(
        """<PackageReference Include="B"/><PackageReference Include="A"/><PackageReference Update="B"/>""",
        "B A")]
    [InlineData(
        """<PackageReference Include="B"/><PackageReference Include="A"/><PackageReference Remove="B"/>""",
        "B A")]
    [InlineData(
        """<PackageReference Include="C"/><PackageReference Include="b"/><PackageReference Include="B"/>""",
        "C b B")]
    [InlineData(
        "<PackageReference Include=\"$(B)\"/><PackageReference Include=\"A\"/>",
        "$(B) A")]
    [InlineData(
        "<PackageReference Include=\"@(B)\"/><PackageReference Include=\"A\"/>",
        "@(B) A")]
    [InlineData(
        "<PackageReference Include=\"B;C\"/><PackageReference Include=\"A\"/>",
        "B;C A")]
    [InlineData(
        "<ProjectReference Include=\"b/*.csproj\"/><ProjectReference Include=\"a\"/>",
        "b/*.csproj a")]
    [InlineData(
        """<PackageReference Include="B"/><PackageReference Include="A" Version="%(PackageReference.Version)"/>""",
        "B A")]
    public void Sorts_References_Only_Where_Their_Order_Cannot_Count(
        string items,
        string expected)
    {
        var formatted
            = Formatted($"<Project><ItemGroup>{items}</ItemGroup></Project>");

        Assert.Equal(
            expected,
            string.Join(
                ' ',
                Includes(formatted)));

        Assert.Equal(
            formatted,
            Formatted(formatted));
    }

    private static IEnumerable<string> Includes(
        string text)
        => System.Xml.Linq.XDocument.Parse(text)
            .Descendants()
            .Select(
                static element => element.Attribute("Include")?.Value)
            .OfType<string>();

    [Fact]
    public void The_Check_Passes_What_The_Layout_May_Change()
        => Assert.Null(
            Failure(
                Plain,
                Plain
                    .Replace(
                        "  ",
                        "\t",
                        StringComparison.Ordinal)
                    .Replace(
                        "<PackageReference Include=\"B\" Version=\"1.0.0\"/>\n\t\t<PackageReference Include=\"A\" Version=\"2.0.0\"/>",
                        "<PackageReference   Include=\"A\"\nVersion='2.0.0' /><PackageReference Include=\"B\" Version=\"1.0.0\" />",
                        StringComparison.Ordinal)));

    [Fact]
    public void The_Check_Reads_The_Bytes()
    {
        const string Text
            = "<Project>\n  <!-- é -->\n</Project>\n";

        string? Of(
            byte[] bytes,
            string original = Text)
            => ProjectCheck.Failure(
                original,
                bytes,
                LineEnding.Lf,
                sortReferences: true);

        Assert.Null(
            Of(
                Bytes(Text)));

        Assert.Contains(
            "byte-order mark",
            Of(
                Encoding.UTF8
                    .GetBytes(Text)),
            StringComparison.Ordinal);

        Assert.Contains(
            "not UTF-8",
            Of(
                [
                    0xEF,
                    0xBB,
                    0xBF,
                    ..Encoding.Latin1
                        .GetBytes(Text),
                ]),
            StringComparison.Ordinal);

        Assert.Contains(
            "one newline",
            Of(
                Bytes(Text.TrimEnd())),
            StringComparison.Ordinal);

        Assert.Contains(
            "one newline",
            Of(
                Bytes($"{Text}\n")),
            StringComparison.Ordinal);

        var crlf
            = Text.Replace(
                "\n",
                "\r\n",
                StringComparison.Ordinal);

        Assert.Contains(
            "line endings",
            Of(
                Bytes(crlf)),
            StringComparison.Ordinal);

        Assert.Contains(
            "line endings",
            Of(
                Bytes(Text),
                crlf),
            StringComparison.Ordinal);

        Assert.Contains(
            "line endings",
            Of(
                Bytes(
                    Text.Replace(
                        "-->\n",
                        "-->\r\n",
                        StringComparison.Ordinal))),
            StringComparison.Ordinal);

        Assert.Null(
            Of(
                Bytes(crlf),
                crlf));
    }

    [Theory]
    // A value, a condition, a name, an attribute.
    [InlineData(
        ">beta<",
        ">beta <",
        "the text of")]
    [InlineData(
        ">beta<",
        "><",
        "<Suffix>")]
    [InlineData(
        "== 'b'",
        "!= 'b'",
        "the attributes of <PropertyGroup>")]
    [InlineData(
        " Condition=\"'$(A)' == 'b'\"",
        "",
        "the attributes of <PropertyGroup>")]
    [InlineData(
        "Version=\"1.0.0\"",
        "version=\"1.0.0\"",
        "the attributes of <PackageReference>")]
    [InlineData(
        "Include=\"B\" Version=\"1.0.0\"",
        "Version=\"1.0.0\" Include=\"B\"",
        "the attributes of <PackageReference>")]
    [InlineData(
        "<Suffix>beta</Suffix>",
        "<suffix>beta</suffix>",
        "<Suffix> became <suffix>")]
    // An element lost, doubled or moved, where the order counts.
    [InlineData(
        "    <Suffix>beta</Suffix>\n",
        "",
        "parts")]
    [InlineData(
        "    <Suffix>beta</Suffix>\n",
        "    <Suffix>beta</Suffix>\n    <Suffix>beta</Suffix>\n",
        "parts")]
    [InlineData(
        "<Suffix>beta</Suffix>\n    <Label>$(Suffix)-1</Label>",
        "<Label>$(Suffix)-1</Label>\n    <Suffix>beta</Suffix>",
        "<Suffix> became <Label>")]
    [InlineData(
        "<Compile Remove=\"Old/**\"/>\n    <Compile Include=\"Old/Kept.cs\"/>",
        "<Compile Include=\"Old/Kept.cs\"/>\n    <Compile Remove=\"Old/**\"/>",
        "the attributes of <Compile>")]
    // A reference that gets the version of its neighbour.
    [InlineData(
        "\"B\" Version=\"1.0.0\"/>\n    <PackageReference Include=\"A\"",
        "\"A\" Version=\"1.0.0\"/>\n    <PackageReference Include=\"B\"",
        "the attributes of <PackageReference>")]
    // A comment lost, changed or moved.
    [InlineData(
        "  <!-- packages -->\n",
        "",
        "parts")]
    [InlineData(
        "<!-- packages -->",
        "<!--packages -->",
        "the text of a comment")]
    [InlineData(
        "  <!-- packages -->\n  <ItemGroup>\n",
        "  <ItemGroup>\n  <!-- packages -->\n",
        "parts")]
    // A tag not closed.
    [InlineData(
        "</Project>",
        "",
        "not well-formed")]
    public void The_Check_Refuses_A_Changed_Project(
        string from,
        string to,
        string reason)
    {
        Assert.Contains(
            from,
            Plain,
            StringComparison.Ordinal);

        Assert.Contains(
            reason,
            Failure(
                Plain,
                Plain
                    .Replace(
                        from,
                        to,
                        StringComparison.Ordinal)
                    .TrimEnd()
                    + "\n")
                ?? "no failure",
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "<Project><ItemGroup xml:space=\"preserve\"> <A Include=\"b\"/></ItemGroup></Project>\n",
        "<Project><ItemGroup xml:space=\"preserve\"><A Include=\"b\"/></ItemGroup></Project>\n")]
    [InlineData(
        "<Project><PropertyGroup><A> </A></PropertyGroup></Project>\n",
        "<Project><PropertyGroup><A></A></PropertyGroup></Project>\n")]
    [InlineData(
        "<Project><PropertyGroup><A></A></PropertyGroup></Project>\n",
        "<Project><PropertyGroup><A/></PropertyGroup></Project>\n")]
    [InlineData(
        "<Project><ItemGroup>a <B/></ItemGroup></Project>\n",
        "<Project><ItemGroup>a<B/></ItemGroup></Project>\n")]
    [InlineData(
        "<Project><PropertyGroup><A><![CDATA[b]]></A></PropertyGroup></Project>\n",
        "<Project><PropertyGroup><A>b</A></PropertyGroup></Project>\n")]
    [InlineData(
        "<Project A=\"b&#xA;c\"/>\n",
        "<Project A=\"b\nc\"/>\n")]
    [InlineData(
        "<?xml version=\"1.0\"?><Project/>\n",
        "<Project/>\n")]
    [InlineData(
        "<?a b?><Project/>\n",
        "<?a c?><Project/>\n")]
    public void The_Check_Refuses_Changed_White_Space_Where_It_Counts(
        string before,
        string after)
    {
        Assert.Null(
            Failure(
                before,
                before));

        Assert.NotNull(
            Failure(
                before,
                after));
    }

    [Theory]
    [InlineData(
        "<Target Name=\"t\">",
        "</Target>",
        "<PackageReference Include=\"B\"/><PackageReference Include=\"A\"/>")]
    [InlineData(
        "<A Include=\"x\">",
        "</A>",
        "<PackageReference Include=\"B\"/><!-- c --><PackageReference Include=\"A\"/>")]
    [InlineData(
        "",
        "",
        """<PackageReference Include="B"/><PackageReference Include="A" Condition="true"/>""")]
    [InlineData(
        "",
        "",
        "<PackageReference Include=\"B\"/><PackageReference Include=\"b\"/>")]
    [InlineData(
        "",
        "",
        "<PackageReference Include=\"B\"/><PackageReference Update=\"A\"/>")]
    [InlineData(
        "",
        "",
        "<Compile Include=\"B\"/><Compile Include=\"A\"/>")]
    public void The_Check_Refuses_Items_That_Changed_Places_Where_The_Order_Counts(
        string before,
        string after,
        string items)
    {
        var split
            = items.LastIndexOf('<');

        string File(
            string content)
            => $"<Project>{before}<ItemGroup>{content}</ItemGroup>{after}</Project>\n";

        Assert.Null(
            Failure(
                File(items),
                File(items)));

        Assert.NotNull(
            Failure(
                File(items),
                File(
                    items[split..] + items[..split])));
    }

    [Fact]
    public void The_Check_Refuses_Sorted_References_When_The_Rule_Is_Off()
    {
        var sorted
            = Formatted(Plain);

        Assert.Null(
            Failure(
                Plain,
                sorted));

        Assert.NotNull(
            ProjectCheck.Failure(
                Plain,
                Bytes(sorted),
                LineEnding.Lf,
                sortReferences: false));
    }

    private static string Formatted(
        string text,
        bool sortReferences = true)
    {
        var formatted
            = ProjectFormatter.Format(
                sortReferences,
                text);

        Assert.True(
            formatted.Text is not null,
            $"{formatted.Message}\n{text}");

        var failure
            = ProjectCheck.Failure(
                text,
                Bytes(formatted.Text),
                LineEnding.Lf,
                sortReferences);

        Assert.True(
            failure is null,
            $"{failure}\n{text}\n---\n{formatted.Text}");

        return formatted.Text;
    }

    private static string? Failure(
        string original,
        string output)
        => ProjectCheck.Failure(
            original,
            Bytes(output),
            LineEnding.Lf,
            sortReferences: true);

    private static byte[] Bytes(
        string text)
        =>
        [
            0xEF,
            0xBB,
            0xBF,
            ..Encoding.UTF8
                .GetBytes(text),
        ];

    [Theory]
    [InlineData(
        "<!-- @csformat-skip -->\n<Project/>",
        true)]
    [InlineData(
        "<?xml version=\"1.0\"?>\n<!-- a -->\n<!--@csformat-skip: vendored-->\n<Project/>",
        true)]
    [InlineData(
        "<!-- @csformat-skip-rule(x) -->\n<Project/>",
        false)]
    [InlineData(
        "<!-- see @csformat-skip -->\n<Project/>",
        false)]
    [InlineData(
        "<Project><!-- @csformat-skip --></Project>",
        false)]
    public void The_Skip_Marker_Counts_In_Front_Of_The_Root(
        string text,
        bool isSkipped)
        => Assert.Equal(
            isSkipped,
            ProjectFormatter.IsSkipped(text));
}
