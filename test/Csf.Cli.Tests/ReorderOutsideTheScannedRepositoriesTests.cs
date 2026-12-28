using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The parameter reorder over a project that a formatted project references from outside the
/// repositories csf scanned for consumers: another repository, or no repository while the
/// formatted files have one. Every project that could call such a project's methods may lie
/// where csf did not look, so its signatures keep their order, and so does a family it
/// implements: a caller csf never saw would pass the old order. The formatted project's own
/// methods reorder as before.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class ReorderOutsideTheScannedRepositoriesTests
    : IDisposable
{
    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-reorder-outside-")
            .FullName;

    [Fact]
    public async Task A_Family_Implemented_In_Another_Repository_Keeps_Its_Order()
    {
        // The interface lives in the scanned repository; a class in another one implements
        // it, and the formatted project reaches both.
        Repository("repo");

        Project(
            reference: null,
            relativeFolder: "repo/core",
            ("Shape.cs",
             "public interface IShape\n{\n    int Area(int width, int height);\n}\n"));

        Repository("other");

        Project(
            reference: "../../repo/core/Core.csproj",
            relativeFolder: "other/impl",
            ("Square.cs",
             "public sealed class Square : IShape\n{\n    public int Area(int width, int height) => width * height;\n}\n"));

        Project(
            reference: "../../other/impl/Impl.csproj",
            relativeFolder: "repo/app",
            ("Use.cs",
             "public class Use\n{\n    public int Run(IShape shape) => shape.Area(2, 3);\n}\n"));

        Assert.Equal(
            0,
            await FormatAsync("repo/app"));

        Assert.Contains(
            "Area(intwidth,intheight);",
            Squeezed("repo/core/Shape.cs"));

        Assert.Contains(
            "Area(intwidth,intheight)=>",
            Squeezed("other/impl/Square.cs"));

        Assert.Contains(
            "shape.Area(2,3)",
            Squeezed("repo/app/Use.cs"));
    }

    [Fact]
    public async Task A_Project_In_A_Submodule_Keeps_Its_Signatures()
    {
        // The walk skips the submodule, and the reorder writes nothing in it either.
        Library("repo/parts/lib");

        GitIgnoredWalkTests.Git(
            Path.Combine(
                _root,
                "repo"),
            "init",
            "--quiet");

        Submodule(
            "parts",
            "repo");

        Project(
            reference: "../parts/lib/Lib.csproj",
            relativeFolder: "repo/app",
            ("Use.cs",
             "public class Use\n{\n    public int Run() => Calc.Sub(10, 3);\n\n    public static int Own(int minuend, int amount) => minuend - amount;\n}\n"));

        Assert.Equal(
            0,
            await FormatAsync("repo"));

        Assert.Contains(
            "public static int Sub(int minuend, int amount) => minuend - amount;",
            await File.ReadAllTextAsync(
                Path.Combine(
                    _root,
                    "repo/parts/lib/Calc.cs")));

        Assert.Contains(
            "Calc.Sub(10,3)",
            Squeezed("repo/app/Use.cs"));

        Assert.Contains(
            "Own(intamount,intminuend)",
            Squeezed("repo/app/Use.cs"));
    }

    // Makes a folder of a repository a repository of its own that the one around it records.
    private void Submodule(
        string name,
        string relativeFolder)
    {
        var repository
            = Path.Combine(
                _root,
                relativeFolder);

        var submodule
            = Path.Combine(
                repository,
                name);

        GitIgnoredWalkTests.Git(
            submodule,
            "init",
            "--quiet");

        GitIgnoredWalkTests.Git(
            submodule,
            "add",
            ".");

        GitIgnoredWalkTests.Git(
            submodule,
            "-c",
            "user.name=Orchard",
            "-c",
            "user.email=orchard@example.invalid",
            "commit",
            "--quiet",
            "-m",
            "plant");

        GitIgnoredWalkTests.Git(
            repository,
            "-c",
            "advice.addEmbeddedRepo=false",
            "add",
            name);
    }

    [Fact]
    public async Task A_Project_In_Another_Repository_Keeps_Its_Signatures()
    {
        // The scratch project has no repository of its own; the library's repository holds a
        // tool, never loaded, that calls the library too.
        Repository("shared");

        Library("shared/lib");

        Project(
            reference: "../lib/Lib.csproj",
            relativeFolder: "shared/tool",
            ("Tool.cs",
             "public class Tool\n{\n    public int Run() => Calc.Sub(10, 3);\n}\n"));

        Project(
            reference: "../shared/lib/Lib.csproj",
            relativeFolder: "scratch",
            ("Use.cs",
             "public class Use\n{\n    public int Run() => Calc.Sub(10, 3);\n\n    public static int Own(int minuend, int amount) => minuend - amount;\n}\n"));

        Assert.Equal(
            0,
            await FormatAsync("scratch"));

        Assert.Contains(
            "Sub(intminuend,intamount)",
            Squeezed("shared/lib/Calc.cs"));

        Assert.Contains(
            "Calc.Sub(10,3)",
            Squeezed("scratch/Use.cs"));

        Assert.Contains(
            "Own(intamount,intminuend)",
            Squeezed("scratch/Use.cs"));
    }

    [Fact]
    public async Task A_Project_Outside_The_Repository_Keeps_Its_Signatures()
    {
        // The formatted project's repository is scanned; the library beside it, in no
        // repository, could have consumers anywhere.
        Repository("app");

        Library("lib");

        Project(
            reference: "../lib/Lib.csproj",
            relativeFolder: "app",
            ("Use.cs",
             "public class Use\n{\n    public int Run() => Calc.Sub(10, 3);\n}\n"));

        Assert.Equal(
            0,
            await FormatAsync("app"));

        Assert.Contains(
            "Sub(intminuend,intamount)",
            Squeezed("lib/Calc.cs"));

        Assert.Contains(
            "Calc.Sub(10,3)",
            Squeezed("app/Use.cs"));
    }

    private void Repository(
        string relativeFolder)
        => Directory.CreateDirectory(
            Path.Combine(
                _root,
                relativeFolder,
                ".git"));

    private void Library(
        string relativeFolder)
        => Project(
            reference: null,
            relativeFolder: relativeFolder,
            ("Calc.cs",
             "public static class Calc\n{\n    public static int Sub(int minuend, int amount) => minuend - amount;\n}\n"));

    // A project named after its folder (`lib` holds Lib.csproj), with one optional
    // ProjectReference and its source files.
    private void Project(
        string? reference,
        string relativeFolder,
        params (string Name, string Text)[] files)
    {
        var name
            = Path.GetFileName(relativeFolder);

        var referenceItem
            = reference is null
            ? ""
            : $"""
                <ItemGroup>
                  <ProjectReference Include="{reference}" />
                </ItemGroup>
              """;

        Write(
            $"{relativeFolder}/{char.ToUpperInvariant(name[0])}{name[1..]}.csproj",
            $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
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
                _root,
                relativePath);

        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            text);
    }

    private async Task<int> FormatAsync(
        string relativeFolder)
    {
        var folder
            = Path.Combine(
                _root,
                relativeFolder);

        return await Program.RunInProcessAsync(
            CommandLineOptions.Parse(
                [
                    "--no-daemon",
                    folder,
                ]),
            FileDiscovery.Discover(
                [
                    folder,
                ])
                .ToList());
    }

    private string Squeezed(
        string relativePath)
        => string.Concat(
            File.ReadAllText(
                Path.Combine(
                    _root,
                    relativePath))
                .Where(
                    character => !char.IsWhiteSpace(character)));

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);
}
