using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf_reorder_parameters = internal</c> through the csf binary, as a library repository
/// runs it: the signatures other repositories call keep their parameter order, the internal
/// ones are sorted with their callers, and csf says once how many it kept. The value is the
/// run's: of the values the run's files resolve to, the one that holds back most decides.
/// </summary>
public sealed class ReorderParametersInternalProcessTests
    : IDisposable
{
    private const string KeptLine
        = "csf: csf_reorder_parameters = internal kept the parameter order of 1 signature(s) that code outside this repository can call";

    private const string Library
        = """
        public static class Files
        {
            public static string Move(string source, string destination)
            {
                return source + "->" + destination;
            }

            internal static string Glue(string tail, string head)
            {
                return head + tail;
            }
        }
        """;

    private const string LibraryUse
        = """
        internal static class Use
        {
            internal static string Run()
            {
                return Files.Move("from", "to") + Files.Glue("b", "a");
            }
        }
        """;

    // What a project that is shipped as a package says of itself. csf does not read it: the
    // repository says `internal` by hand.
    private const string Packed
        = """
            <PackageId>Orchard.Files</PackageId>
            <Version>1.2.3</Version>
            <GeneratePackageOnBuild>true</GeneratePackageOnBuild>
        """;

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-reorder-internal-")
            .FullName;

    public ReorderParametersInternalProcessTests()
    {
        Directory.CreateDirectory(RuntimeDirectory);

        Directory.CreateDirectory(
            Path.Combine(
                Work,
                ".git"));
    }

    private string RuntimeDirectory
        => Path.Combine(
            _root,
            "runtime");

    private string Work
        => Path.Combine(
            _root,
            "work");

    [Fact]
    public async Task A_Family_That_Crosses_Two_Projects_Is_Held_As_A_Whole()
    {
        // The interface is public in the library; its implementation is internal to the
        // application. Reordered alone, the implementation would no longer implement it.
        Write(
            ".editorconfig",
            "root = true\n\n[*.cs]\ncsf_reorder_parameters = internal\n");

        Project(
            properties: Packed,
            reference: null,
            relativeFolder: "lib",
            ("Shape.cs",
             "public interface IShape\n{\n    int Area(int width, int height);\n}\n"));

        Project(
            properties: "",
            reference: "../lib/Lib.csproj",
            relativeFolder: "app",
            ("Square.cs",
             "internal sealed class Square : IShape\n{\n    public int Area(int width, int height) => width * height;\n\n    internal int Unit() => Area(1, 2);\n\n    internal static int Grow(int size, int by) => size + by;\n\n    internal static int Twice() => Grow(1, 2);\n}\n"));

        var run
            = await FormatAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "Area(intwidth,intheight);",
            Squeezed("lib/Shape.cs"));

        Assert.Contains(
            "Area(intwidth,intheight)=>",
            Squeezed("app/Square.cs"));

        Assert.Contains(
            "Area(1,2)",
            Squeezed("app/Square.cs"));

        Assert.Contains(
            "Grow(intby,intsize)",
            Squeezed("app/Square.cs"));

        Assert.Contains(
            "Grow(2,1)",
            Squeezed("app/Square.cs"));

        Assert.Equal(
            1,
            Occurrences(
                KeptLine,
                run.StandardError));
    }

    [Fact]
    public async Task A_Packed_Librarys_Public_Signature_Keeps_Its_Order_Under_Internal()
    {
        Write(
            ".editorconfig",
            "root = true\n\n[*.cs]\ncsf_reorder_parameters = internal\n");

        Project(
            properties: Packed,
            reference: null,
            relativeFolder: "lib",
            ("Files.cs",
             Library),
            ("Use.cs",
             LibraryUse));

        var run
            = await FormatAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "Move(stringsource,stringdestination)",
            Squeezed("lib/Files.cs"));

        Assert.Contains(
            "Glue(stringhead,stringtail)",
            Squeezed("lib/Files.cs"));

        Assert.Contains(
            "Files.Move(\"from\",\"to\")",
            Squeezed("lib/Use.cs"));

        Assert.Contains(
            "Files.Glue(\"a\",\"b\")",
            Squeezed("lib/Use.cs"));

        Assert.Equal(
            1,
            Occurrences(
                KeptLine,
                run.StandardError));
    }

    [Fact]
    public async Task A_Second_Run_Changes_Nothing_And_Says_The_Line_Again()
    {
        Write(
            ".editorconfig",
            "root = true\n\n[*.cs]\ncsf_reorder_parameters = internal\n");

        Project(
            properties: Packed,
            reference: null,
            relativeFolder: "lib",
            ("Files.cs",
             Library),
            ("Use.cs",
             LibraryUse));

        await FormatAsync();

        var check
            = await CsfProcess.RunAsync(
                Work,
                [
                    "--no-daemon",
                    "--check",
                    ".",
                ],
                RuntimeDirectory);

        Assert.True(
            check.ExitCode == 0,
            check.ToString());

        Assert.Equal(
            1,
            Occurrences(
                KeptLine,
                check.StandardError));
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    [Fact]
    public async Task One_File_That_Says_False_Switches_The_Reorder_Off_For_The_Run()
    {
        Write(
            ".editorconfig",
            "root = true\n\n[*.cs]\ncsf_reorder_parameters = internal\n");

        Write(
            "lib/legacy/.editorconfig",
            "[*.cs]\ncsf_reorder_parameters = false\n");

        Project(
            properties: Packed,
            reference: null,
            relativeFolder: "lib",
            ("Files.cs",
             Library),
            ("Use.cs",
             LibraryUse),
            ("legacy/Old.cs",
             "internal static class Old\n{\n}\n"));

        var run
            = await FormatAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "Glue(stringtail,stringhead)",
            Squeezed("lib/Files.cs"));

        Assert.Contains(
            "Files.Glue(\"b\",\"a\")",
            Squeezed("lib/Use.cs"));

        Assert.DoesNotContain(
            "csf_reorder_parameters",
            run.StandardError);
    }

    [Fact]
    public async Task One_File_That_Says_Internal_Holds_The_Public_Signatures_Of_The_Whole_Run()
    {
        // Only the folder `api` says internal; the run is internal all the same, so the
        // public signature beside it, in a folder that says nothing, is kept too.
        Write(
            ".editorconfig",
            "root = true\n");

        Write(
            "lib/api/.editorconfig",
            "[*.cs]\ncsf_reorder_parameters = internal\n");

        Project(
            properties: Packed,
            reference: null,
            relativeFolder: "lib",
            ("Files.cs",
             Library),
            ("Use.cs",
             LibraryUse),
            ("api/Marker.cs",
             "internal static class Marker\n{\n}\n"));

        var run
            = await FormatAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "Move(stringsource,stringdestination)",
            Squeezed("lib/Files.cs"));

        Assert.Contains(
            "Glue(stringhead,stringtail)",
            Squeezed("lib/Files.cs"));

        Assert.Equal(
            1,
            Occurrences(
                KeptLine,
                run.StandardError));
    }

    private static int Occurrences(
        string line,
        string text)
        => text
            .Split('\n')
            .Count(
                candidate => candidate.TrimEnd('\r')
                    == line);

    [Fact]
    public async Task Without_The_Key_A_Packed_Librarys_Public_Signature_Is_Sorted()
    {
        // The default stays `true`: csf does not read the packing properties, and a
        // repository that wants its public signatures kept says so.
        Project(
            properties: Packed,
            reference: null,
            relativeFolder: "lib",
            ("Files.cs",
             Library),
            ("Use.cs",
             LibraryUse));

        var run
            = await FormatAsync();

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Contains(
            "Move(stringdestination,stringsource)",
            Squeezed("lib/Files.cs"));

        Assert.Contains(
            "Files.Move(\"to\",\"from\")",
            Squeezed("lib/Use.cs"));

        Assert.DoesNotContain(
            "csf_reorder_parameters",
            run.StandardError);
    }

    // A project named after its folder (`lib` holds Lib.csproj), with extra lines for its
    // property group, one optional ProjectReference and its source files.
    private void Project(
        string properties,
        string? reference,
        string relativeFolder,
        params (string Name, string Text)[] files)
    {
        var referenceItem
            = reference is null
            ? ""
            : $"""
                <ItemGroup>
                  <ProjectReference Include="{reference}" />
                </ItemGroup>
              """;

        Write(
            $"{relativeFolder}/{char.ToUpperInvariant(relativeFolder[0])}{relativeFolder[1..]}.csproj",
            $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
            {properties}
              </PropertyGroup>
            {referenceItem}
            </Project>
            """);

        foreach (var (fileName, text) in files)
        {
            Write(
                $"{relativeFolder}/{fileName}",
                text);
        }
    }

    private void Write(
        string relativePath,
        string text)
    {
        var path
            = Path.Combine(
                Work,
                relativePath);

        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            text);
    }

    private async Task<CsfRun> FormatAsync()
        => await CsfProcess.RunAsync(
            Work,
            [
                "--no-daemon",
                ".",
            ],
            RuntimeDirectory);

    private string Squeezed(
        string relativePath)
        => string.Concat(
            File.ReadAllText(
                Path.Combine(
                    Work,
                    relativePath))
                .Where(
                    character => !char.IsWhiteSpace(character)));
}
