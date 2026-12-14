using System.Text.RegularExpressions;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Member order keeps an initializer that may run code in its place (spec § 4.7,
/// initialization order). When the project loads, csf proves from the compiled code which
/// initializers run none, so a value whose type alone shows it runs no code sorts like any
/// other: <c>null!</c> into a class another file declares, <c>typeof</c> into <c>Type</c>.
/// The proof comes from the project, not from the files a run is given.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class MemberOrderProofTests
    : IDisposable
{
    private const string Gate
        = "namespace P;\npublic static class Gate\n{\n    public static int Open() => 1;\n}\n";

    private const string Widget
        = "namespace P;\npublic class Widget\n{\n}\n";

    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-member-proof-")
            .FullName;

    // _gate runs code. _beta and _alpha run none, which only their types show: typeof into
    // Type, and null! into Widget, which another file of the project declares. The run is
    // given Holder.cs alone, as a hook given one staged file would be, and a run over the
    // whole project then leaves the file as it is.
    [Fact]
    public async Task A_Member_The_Project_Proves_Runs_No_Code_Sorts_Among_Those_That_Run_None()
    {
        WriteProject();

        var holder
            = Write(
                "Holder.cs",
                Holder(
                    "Widget"));

        Assert
            .Equal(
                0,
                await FormatAsync(
                    holder));

        var formatted
            = File
                .ReadAllText(
                    holder);

        Assert
            .Equal(
                [
                    "_gate",
                    "_alpha",
                    "_beta"
                ],
                FieldOrder(
                    formatted));

        Assert
            .Equal(
                0,
                await FormatAsync(
                    _root));

        Assert
            .Equal(
                formatted,
                File
                    .ReadAllText(
                        holder));
    }

    // Amount converts from a string with an operator of its own: a call.
    [Fact]
    public async Task A_Member_Whose_Value_Converts_By_A_User_Defined_Operator_Keeps_Its_Place()
    {
        WriteProject();

        Write(
            "Amount.cs",
            "namespace P;\npublic struct Amount\n{\n    public static implicit operator Amount(string text) => default;\n}\n");

        var holder
            = Write(
                "Holder.cs",
                Holder(
                    "Amount",
                    "\"text\""));

        Assert
            .Equal(
                0,
                await FormatAsync(
                    holder));

        Assert
            .Equal(
                [
                    "_gate",
                    "_beta",
                    "_alpha"
                ],
                FieldOrder(
                    File
                        .ReadAllText(
                            holder)));
    }

    // The control for the proof: an _alpha whose value is a call keeps its place with the
    // project loaded too.
    [Fact]
    public async Task A_Member_Whose_Value_Is_A_Call_Keeps_Its_Place_With_The_Project_Loaded()
    {
        WriteProject();

        var holder
            = Write(
                "Holder.cs",
                Holder(
                    "int",
                    "Gate.Open()"));

        Assert
            .Equal(
                0,
                await FormatAsync(
                    holder));

        Assert
            .Equal(
                [
                    "_gate",
                    "_beta",
                    "_alpha"
                ],
                FieldOrder(
                    File
                        .ReadAllText(
                            holder)));
    }

    private void WriteProject()
    {
        File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        "P.csproj"),
                $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>""");

        Write(
            "Gate.cs",
            Gate);

        Write(
            "Widget.cs",
            Widget);
    }

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    // With no project there is no compiled code to prove anything: the syntax decides, and
    // it cannot see that either value runs no code.
    [Fact]
    public async Task Without_A_Project_The_Syntax_Decides()
    {
        Write(
            "Gate.cs",
            Gate);

        Write(
            "Widget.cs",
            Widget);

        var holder
            = Write(
                "Holder.cs",
                Holder(
                    "Widget"));

        Assert
            .Equal(
                0,
                await FormatAsync(
                    holder));

        Assert
            .Equal(
                [
                    "_gate",
                    "_beta",
                    "_alpha"
                ],
                FieldOrder(
                    File
                        .ReadAllText(
                            holder)));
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

    private static string Holder(
        string alphaType,
        string alphaValue = "null!")
        => $"namespace P;\npublic class Holder\n{{\n    private readonly int _gate = Gate.Open();\n    private System.Type _beta = typeof(Holder);\n    private {alphaType} _alpha = {alphaValue};\n}}\n";

    // The in-process run csf's command line takes, over what discovery finds in target.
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

    private static string[] FieldOrder(
        string text)
        => Regex
            .Matches(
                text,
                @"\b_(gate|beta|alpha)\b")
            .Select(match => match.Value)
            .Distinct()
            .ToArray();
}
