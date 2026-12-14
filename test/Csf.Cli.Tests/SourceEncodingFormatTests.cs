using System.Text;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// csf reads a file strictly in the encoding its byte-order mark names (UTF-8 without one).
/// A file holding a byte sequence that is not valid there is reported (exit 2) and left as
/// it is, never written back with U+FFFD in place of its bytes: when csf formats it, and
/// when a parameter reorder would have to rewrite it as a caller. Each case has a control
/// whose file is valid and does get written.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class SourceEncodingFormatTests
    : IDisposable
{
    private const string Calc
        = "namespace P;\npublic static class Calc\n{\n    public static int Sub(int b, int a) => a - b;\n}\n";

    // The member's indentation needs formatting, so csf writes the file when it may.
    private const string Misindented
        = "namespace L;\n// café\npublic class A\n{\n        public int F() => 1;\n}\n";

    private const string Use
        = "namespace P;\n// café\npublic static class Use\n{\n    public static int Run() => Calc.Sub(1, 2);\n}\n";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-encoding-")
            .FullName;

    [Fact]
    public async Task A_File_That_Is_Not_Valid_Utf8_Is_Reported_And_Left_As_It_Is()
    {
        var path
            = Write(
                WithInvalidBytes(
                    Encoding.UTF8,
                    [
                        0xE9
                    ],
                    [],
                    Misindented),
                "A.cs");

        var before
            = File
                .ReadAllBytes(
                    path);

        Assert
            .Equal(
                2,
                await FormatAsync(
                    path));

        Assert
            .Equal(
                before,
                File
                    .ReadAllBytes(
                        path));
    }

    [Fact]
    public async Task A_Parameter_Reorder_Is_Made_When_Every_File_It_Rewrites_Is_Valid()
    {
        WriteProject(
            Encoding
                .UTF8
                .GetBytes(
                    Use));

        Assert
            .Equal(
                0,
                await FormatAsync(
                    _root));

        Assert
            .Contains(
                "Sub(inta,intb)",
                Compact(
                    Text(
                        "Calc.cs")));

        Assert
            .Contains(
                "Calc.Sub(2,1)",
                Compact(
                    Text(
                        "Use.cs")));
    }

    [Fact]
    public async Task A_Parameter_Reorder_Is_Not_Made_When_A_Caller_Inside_The_Scope_Is_Not_Valid_Utf8()
    {
        var use
            = WriteProject(
                WithInvalidBytes(
                    Encoding.UTF8,
                    [
                        0xE9
                    ],
                    [],
                    Use));

        var before
            = File
                .ReadAllBytes(
                    use);

        Assert
            .Equal(
                2,
                await FormatAsync(
                    _root));

        Assert
            .Contains(
                "Sub(intb,inta)",
                Compact(
                    Text(
                        "Calc.cs")));

        Assert
            .Equal(
                before,
                File
                    .ReadAllBytes(
                        use));
    }

    [Fact]
    public async Task A_Parameter_Reorder_Is_Not_Made_When_A_Caller_Outside_The_Scope_Is_Not_Valid_Utf8()
    {
        var use
            = WriteProject(
                WithInvalidBytes(
                    Encoding.UTF8,
                    [
                        0xE9
                    ],
                    [],
                    Use));

        var before
            = File
                .ReadAllBytes(
                    use);

        Assert
            .Equal(
                0,
                await FormatAsync(
                    Path
                        .Combine(
                            _root,
                            "Calc.cs")));

        Assert
            .Contains(
                "Sub(intb,inta)",
                Compact(
                    Text(
                        "Calc.cs")));

        Assert
            .Equal(
                before,
                File
                    .ReadAllBytes(
                        use));
    }

    // A project whose parameter reorder (Sub's b, a to a, b) rewrites Calc.cs and its
    // caller Use.cs; returns Use.cs's path.
    private string WriteProject(
        byte[] use)
    {
        File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        "P.csproj"),
                $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework></PropertyGroup></Project>""");

        Write(
            Encoding
                .UTF8
                .GetBytes(
                    Calc),
            "Calc.cs");

        return Write(
            use,
            "Use.cs");
    }

    // The in-process run csf's command line takes, over what discovery finds in target.
    // The text without its whitespace: csf lays a parameter list out one parameter per line,
    // and these tests are about the order.
    private static string Compact(
        string text)
        => string
            .Concat(
                text
                    .Where(
                        character =>
                            !char
                                .IsWhiteSpace(
                                    character)));

    private string Text(
        string name)
        => File
            .ReadAllText(
                Path
                    .Combine(
                        _root,
                        name));

    [Fact]
    public async Task A_Utf16_File_With_A_Lone_Surrogate_Is_Reported_And_Left_As_It_Is()
    {
        var path
            = Write(
                WithInvalidBytes(
                    Encoding.Unicode,
                    [
                        0x00,
                        0xD8
                    ],
                    [
                        0xFF,
                        0xFE
                    ],
                    Misindented),
                "A.cs");

        var before
            = File
                .ReadAllBytes(
                    path);

        Assert
            .Equal(
                2,
                await FormatAsync(
                    path));

        Assert
            .Equal(
                before,
                File
                    .ReadAllBytes(
                        path));
    }

    // The text's encoded bytes with its one é replaced by invalid, after preamble.
    private static byte[] WithInvalidBytes(
        Encoding encoding,
        byte[] invalid,
        byte[] preamble,
        string text)
    {
        var parts
            = text
                .Split(
                    'é');

        return [
            ..preamble,
            ..encoding
                .GetBytes(
                    parts[0]),
            ..invalid,
            ..encoding
                .GetBytes(
                    parts[1])
        ];
    }

    [Fact]
    public async Task A_Valid_File_Is_Formatted_And_Keeps_Its_Characters()
    {
        var path
            = Write(
                Encoding
                    .UTF8
                    .GetBytes(
                        Misindented),
                "A.cs");

        Assert
            .Equal(
                0,
                await FormatAsync(
                    path));

        var text
            = File
                .ReadAllText(
                    path);

        Assert
            .NotEqual(
                Misindented,
                text);

        Assert
            .Contains(
                "// café",
                text);
    }

    private string Write(
        byte[] bytes,
        string name)
    {
        var path
            = Path
                .Combine(
                    _root,
                    name);

        File
            .WriteAllBytes(
                path,
                bytes);

        return path;
    }

    private static async Task<int> FormatAsync(
        string target)
        => await Program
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

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);
}
