using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The path <c>Main</c> takes (discovery, then the in-process format with the reorder on),
/// over small repositories where a caller of a reordered method sits outside the folder
/// csf is given. Before 2026-12-14: one file csf could not parse made it exit before it
/// wrote the callers outside that folder, so the declaration was reordered and the call was
/// not; a caller it did write lost its CRLF line endings; a consuming project no solution
/// lists was never seen, so its call kept the old order; and a caller that mixes line
/// endings was left unchanged while its method was reordered. Each case printed 3 − 10
/// where the program meant 10 − 3.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class ReorderCallerCompletenessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-reorder-callers-")
            .FullName;

    [Fact]
    public async Task A_Caller_Outside_The_Scope_Keeps_Its_Line_Endings()
    {
        Library();

        Consumer(
            "class Use\r\n{\r\n    int Run() => Calc.Sub(10, 3);\r\n}\r\n");

        Write(
            "All.slnx",
            "<Solution>\n  <Project Path=\"lib/Lib.csproj\" />\n  <Project Path=\"app/App.csproj\" />\n</Solution>\n");

        await FormatAsync(
            "lib");

        var use
            = File
                .ReadAllText(
                    Path
                        .Combine(
                            _root,
                            "app/Use.cs"));

        Assert
            .Contains(
                "Calc.Sub(3, 10)",
                use);

        Assert
            .Equal(
                4,
                use.Split("\r\n").Length - 1);

        Assert
            .DoesNotContain(
                "\n",
                use
                    .Replace(
                        "\r\n",
                        string.Empty));
    }

    [Fact]
    public async Task A_Caller_That_Mixes_Line_Endings_Keeps_The_Method_As_It_Is()
    {
        Library();

        Write(
            "lib/Use.cs",
            "class Use\r\n{\r\n    int Run() => Calc.Sub(10, 3);\n}\n");

        var exitCode
            = await FormatAsync(
                "lib");

        Assert
            .Equal(
                0,
                exitCode);

        Assert
            .Contains(
                "Sub(intminuend,intamount)",
                Squeezed(
                    "lib/Calc.cs"));
    }

    [Fact]
    public async Task A_Consumer_No_Solution_Lists_Is_Rewritten()
    {
        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        _root,
                        ".git"));

        Library();

        Consumer(
            "class Use\n{\n    int Run() => Calc.Sub(10, 3);\n}\n");

        var exitCode
            = await FormatAsync(
                "lib");

        Assert
            .Equal(
                0,
                exitCode);

        Assert
            .Contains(
                "Sub(intamount,intminuend)",
                Squeezed(
                    "lib/Calc.cs"));

        Assert
            .Contains(
                "Calc.Sub(3,10)",
                Squeezed(
                    "app/Use.cs"));
    }

    [Fact]
    public async Task An_Error_In_Scope_Still_Writes_The_Callers_Outside_It()
    {
        Library();

        Write(
            "lib/Templates/Item.cs",
            "class $safeitemname$ { }\n");

        Consumer(
            "class Use\n{\n    int Run() => Calc.Sub(10, 3);\n}\n");

        Write(
            "All.slnx",
            "<Solution>\n  <Project Path=\"lib/Lib.csproj\" />\n  <Project Path=\"app/App.csproj\" />\n</Solution>\n");

        var exitCode
            = await FormatAsync(
                "lib");

        Assert
            .Equal(
                2,
                exitCode);

        Assert
            .Contains(
                "Sub(intamount,intminuend)",
                Squeezed(
                    "lib/Calc.cs"));

        Assert
            .Contains(
                "Calc.Sub(3,10)",
                Squeezed(
                    "app/Use.cs"));
    }

    private void Library()
    {
        Write(
            "lib/Lib.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <Compile Remove="Templates/**" />
              </ItemGroup>
            </Project>
            """);

        Write(
            "lib/Calc.cs",
            "public static class Calc\n{\n    public static int Sub(int minuend, int amount) => minuend - amount;\n}\n");
    }

    private void Consumer(
        string use)
    {
        Write(
            "app/App.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../lib/Lib.csproj" />
              </ItemGroup>
            </Project>
            """);

        Write(
            "app/Use.cs",
            use);
    }

    private void Write(
        string relativePath,
        string text)
    {
        var path
            = Path
                .Combine(
                    _root,
                    relativePath);

        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        path)!);

        File
            .WriteAllText(
                path,
                text);
    }

    private async Task<int> FormatAsync(
        string relativeFolder)
    {
        var folder
            = Path
                .Combine(
                    _root,
                    relativeFolder);

        return await Program
            .RunInProcessAsync(
                CommandLineOptions
                    .Parse(
                        [
                            "--no-daemon",
                            "--no-cache",
                            folder
                        ]),
                FileDiscovery
                    .Discover(
                        [
                            folder
                        ])
                    .ToList());
    }

    private string Squeezed(
        string relativePath)
        => string
            .Concat(
                File
                    .ReadAllText(
                        Path
                            .Combine(
                                _root,
                                relativePath))
                    .Where(
                        character =>
                            !char
                                .IsWhiteSpace(
                                    character)));

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);
}
