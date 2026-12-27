using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A program of one file (<c>dotnet run app.cs</c>) starts with <c>#!</c> or <c>#:</c> lines,
/// which no other C# file may hold. csf formats it like any other file, and it still runs.
/// </summary>
public sealed class FileBasedProgramTests
    : IDisposable
{
    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-program-")
            .FullName;

    [Theory]
    [InlineData("root = true\n")]
    [InlineData("root = true\n[*.cs]\ncharset = utf-8-bom\n")]
    [InlineData("root = true\n[*.cs]\nend_of_line = lf\n")]
    public async Task A_File_That_Starts_With_A_Shebang_Gets_No_Byte_Order_Mark(
        string editorConfig)
    {
        File.WriteAllText(
            Path.Combine(
                _root,
                ".editorconfig"),
            editorConfig);

        var path
            = Path.Combine(
                _root,
                "app.cs");

        File.WriteAllText(
            path,
            "#!/usr/bin/env dotnet\nusing System;\nConsole.WriteLine( 1 );\n");

        Assert.Equal(
            FormatStatus.Changed,
            (await FormatAsync(path)).Status);

        Assert.Equal(
            "#!/usr/bin/env dotnet\nusing System;\n\nConsole.WriteLine(1);\n"u8
                .ToArray(),
            File.ReadAllBytes(path));

        Assert.Equal(
            FormatStatus.NoChange,
            (await FormatAsync(path)).Status);
    }

    [Fact]
    public async Task A_File_With_Package_Lines_Only_Gets_Its_Mark_As_Any_Other()
    {
        File.WriteAllText(
            Path.Combine(
                _root,
                ".editorconfig"),
            "root = true\n");

        var path
            = Path.Combine(
                _root,
                "app.cs");

        File.WriteAllText(
            path,
            "#:package A@1.0.0\nSystem.Console.WriteLine( 1 );\n");

        await FormatAsync(path);

        Assert.Equal(
            "\uFEFF#:package A@1.0.0\nSystem.Console.WriteLine(1);\n",
            System.Text.Encoding.UTF8
                .GetString(
                    File.ReadAllBytes(path)));
    }

    // The control: the lines are taken where the language has them, at the top of the file.
    [Fact]
    public async Task A_Package_Line_Below_Code_Is_Still_Refused()
    {
        File.WriteAllText(
            Path.Combine(
                _root,
                ".editorconfig"),
            "root = true\n");

        var path
            = Path.Combine(
                _root,
                "app.cs");

        File.WriteAllText(
            path,
            "System.Console.WriteLine( 1 );\n#:package A@1.0.0\n");

        Assert.Equal(
            FormatStatus.Errored,
            (await FormatAsync(path)).Status);
    }

    private static Task<FormatResult> FormatAsync(
        string path)
        => new FormatRunner(
            resolver: CsfConfigResolver.ForScope(
                [
                    path,
                ]))
            .FormatAsync(
                captureText: false,
                checkOnly: false,
                path: path,
                useWorkspace: false);

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);
}
