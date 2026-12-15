using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// End to end: with the project loaded, a type a serializer reads keeps its serialized
/// members in the order written through both member reorder passes, the run reports it, and
/// a second run changes nothing. Without a project the syntax alone decides.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class SerializedMemberOrderProofTests
    : IDisposable
{
    private const string Dto
        = """
          public class Dto
          {
              public int Z { get; set; }
              public int A { get; set; }
              public Inner Inner { get; set; } = new();
          }

          public class Inner
          {
              public int Y { get; set; }
              public int B { get; set; }
          }
          """;

    private const string Plain
        = """
          public class Plain
          {
              public int Z { get; set; }
              public int A { get; set; }
          }
          """;

    private const string Use
        = """
          public static class Use
          {
              public static string Json() => System.Text.Json.JsonSerializer.Serialize(new Dto());
          }
          """;

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-serialized-order-")
            .FullName;

    [Fact]
    public async Task A_Serialized_Type_Keeps_Its_Order_Is_Reported_And_Stays_Put_On_A_Second_Run()
    {
        WriteProject();

        var dto
            = Write(
                "Dto.cs",
                Dto);

        var plain
            = Write(
                "Plain.cs",
                Plain);

        Write(
            "Use.cs",
            Use);

        var (
            exitCode,
            standardError)
            = await FormatAsync(
                _root);

        Assert
            .Equal(
                0,
                exitCode);

        var dtoText
            = File
                .ReadAllText(
                    dto);

        Assert
            .Equal(
                [
                    "Z",
                    "A",
                    "Inner",
                    "Y",
                    "B"
                ],
                PropertyOrder(
                    dtoText));

        Assert
            .Equal(
                [
                    "A",
                    "Z"
                ],
                PropertyOrder(
                    File
                        .ReadAllText(
                            plain)));

        Assert
            .Contains(
                "Dto.cs: 1: Dto keeps its written member order because System.Text.Json.JsonSerializer.Serialize reads it (Use.cs:3); give its 3 serialized members an explicit order",
                standardError);

        // The line is the type's line in the formatted file, which is what the reader has.
        Assert
            .Contains(
                "Dto.cs: 11: Inner keeps its written member order because it is the type of Dto.Inner, which is serialized; give its 2 serialized members an explicit order",
                standardError);

        var (
            secondExitCode,
            _)
            = await FormatAsync(
                _root);

        Assert
            .Equal(
                0,
                secondExitCode);

        Assert
            .Equal(
                dtoText,
                File
                    .ReadAllText(
                        dto));
    }

    private void WriteProject()
        => File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        "P.csproj"),
                $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework><Nullable>disable</Nullable></PropertyGroup></Project>""");

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    [Fact]
    public async Task Without_A_Project_The_Syntax_Alone_Decides()
    {
        var dto
            = Write(
                "Dto.cs",
                Dto);

        var (
            exitCode,
            standardError)
            = await FormatAsync(
                dto);

        Assert
            .Equal(
                0,
                exitCode);

        Assert
            .Equal(
                [
                    "A",
                    "Inner",
                    "Z",
                    "B",
                    "Y"
                ],
                PropertyOrder(
                    File
                        .ReadAllText(
                            dto)));

        Assert
            .DoesNotContain(
                "keeps its written member order",
                standardError);
    }

    private string Write(
        string name,
        string text)
    {
        var path
            = Path
                .Combine(
                    _root,
                    name);

        File
            .WriteAllText(
                path,
                text);

        return path;
    }

    // The run's exit code and what it wrote to standard error.
    private static async Task<(int ExitCode, string StandardError)> FormatAsync(
        string target)
    {
        var previous
            = Console.Error;

        using StringWriter captured
            = new();

        Console
            .SetError(
                captured);

        try
        {
            var exitCode
                = await Program
                    .RunInProcessAsync(
                        CommandLineOptions
                            .Parse(
                                [
                                    "--no-daemon",
                                    "--no-cache",
                                    target
                                ]),
                        FileDiscovery
                            .Discover(
                                [
                                    target
                                ])
                            .ToList());

            return (
                exitCode,
                captured
                    .ToString());
        }
        finally
        {
            Console
                .SetError(
                    previous);
        }
    }

    private static string[] PropertyOrder(
        string text)
        => System
            .Text
            .RegularExpressions
            .Regex
            .Matches(
                text,
                @"public (?:int|Inner) (\w+) \{ get; set; \}")
            .Select(match => match.Groups[1].Value)
            .ToArray();
}
