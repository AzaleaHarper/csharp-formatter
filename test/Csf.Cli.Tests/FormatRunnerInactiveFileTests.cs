using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// csf formats every <c>#if</c> branch (spec § 14): after the default configuration
/// (no symbols defined) it formats the file once per symbol set that turns on a branch
/// still off. A whole-file <c>#if SYMBOL</c> wrap, which parses as an EMPTY compilation
/// unit plus disabled trivia, is formatted that way too. Only a body no symbol set can turn
/// on, or one that does not parse when on, is left as written, and that is said.
/// </summary>
public sealed class FormatRunnerInactiveFileTests
{
    [Fact]
    public async Task A_Branch_That_Does_Not_Parse_When_On_Is_Left_As_Written_And_Said()
    {
        var result
            = await FormatAsync(
                """
                namespace Foo;
                public class Bar
                {
                #if NEVER
                    this is not C# {{{
                #endif
                    public int Value=1;
                }
                """);

        Assert.Contains(
            "    this is not C# {{{",
            result.FormattedText);

        Assert.Contains(
            "    public int Value\n        = 1;",
            result.FormattedText);

        Assert.Contains(
            result.Warnings,
            warning => warning.Contains(
                "left the #if branches on under NEVER as written"));
    }

    // The guard clause would take the brace of the branch it sees and leave the other's open.
    [Fact]
    public async Task A_Branch_That_Opens_A_Brace_Closed_Behind_It_Keeps_The_File_Compiling()
    {
        var result
            = await FormatAsync(
                OpensABrace("if (high)\n        {"));

        foreach (var symbols in new string[][]
            {
                [],
                [
                    "WIDE",
                ],
            })
        {
            Assert.DoesNotContain(
                Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
                    result.FormattedText!,
                    Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default
                        .WithPreprocessorSymbols(symbols))
                    .GetDiagnostics(),
                diagnostic => diagnostic.Severity
                    == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        }

        Assert.Contains(
            "Add(\n                1,\n                2);",
            result.FormattedText);

        Assert.Contains(
            result.Warnings,
            warning => warning.Contains("changed the layout only"));
    }

    private static string OpensABrace(
        string otherBranch)
        => "class A\n{\n    void Fill(bool wide, bool high)\n    {\n#if WIDE\n"
        + "        if (wide)\n        {\n#else\n        "
        + otherBranch
        + "\n#endif\n            Add( 1,2 );\n            Add( 2,3 );\n        }\n    }\n}\n";

    [Theory]
    [InlineData("class A;\n/// the end")]
    [InlineData("class A\n{\n}\n/// <summary>x</summary>")]
    [InlineData("class A;\r\n/// the end")]
    public async Task A_Doc_Comment_That_Ends_The_File_Without_A_Line_Break_Is_Kept(
        string source)
    {
        var result
            = await FormatAsync(source);

        Assert.NotEqual(
            FormatStatus.Errored,
            result.Status);

        Assert.EndsWith(
            source[
                source.IndexOf(
                    "///",
                    StringComparison.Ordinal)..],
            result
                .FormattedText!
                .TrimEnd());
    }

    [Fact]
    public async Task An_Inactive_Branch_Is_Formatted_And_A_Second_Run_Changes_Nothing()
    {
        var result
            = await FormatAsync(
                """
                namespace Foo;
                public class Bar
                {
                #if FEATURE_X
                    public int Hidden=1;
                #elif LEGACY
                    public int Old(){return 1;}
                #endif
                    public int Value=1;
                }
                """);

        Assert.Contains(
            "    public int Hidden\n        = 1;",
            result.FormattedText);

        Assert.Contains(
            "    public int Old()\n    {\n        return 1;\n    }",
            result.FormattedText);

        Assert.Empty(result.Warnings);

        var second
            = await FormatAsync(result.FormattedText!);

        Assert.Equal(
            FormatStatus.NoChange,
            second.Status);
    }

    // The control: branches that hold whole statements get the guard clause as before.
    [Fact]
    public async Task Branches_Of_Whole_Statements_Are_Rewritten_As_Ever()
    {
        var result
            = await FormatAsync(
                "class A\n{\n    void Fill(bool high)\n    {\n#if WIDE\n"
                    + "        Add(3);\n#endif\n"
                    + "        if (high)\n        {\n            Add(1);\n"
                    + "            Add(2);\n        }\n    }\n}\n");

        Assert.Contains(
            "if (!high)",
            result.FormattedText);

        Assert.DoesNotContain(
            result.Warnings,
            warning => warning.Contains("changed the layout only"));
    }

    [Fact]
    public async Task Whole_File_If_Wrap_Is_Formatted_Under_The_Symbol_That_Turns_It_On()
    {
        var result
            = await FormatAsync(
                """
                #if FEATURE_X
                namespace Foo;
                public class Bar
                {
                    public int Value=1;
                }
                #endif
                """);

        Assert.Contains(
            "    public int Value\n        = 1;",
            result.FormattedText);

        Assert.DoesNotContain(
            result.Warnings,
            warning => warning.Contains("entire body is inactive"));
    }

    [Fact]
    public async Task Whole_File_Wrap_No_Symbol_Set_Turns_On_Is_Left_Unchanged_And_Said()
    {
        var result
            = await FormatAsync(
                """
                #if false
                namespace Foo;
                public class Bar { public int Value=1; }
                #endif
                """);

        Assert.Equal(
            FormatStatus.NoChange,
            result.Status);

        Assert.Contains(
            result.Warnings,
            warning => warning.Contains("entire body is inactive"));
    }

    private static async Task<FormatResult> FormatAsync(
        string source)
    {
        var directory
            = Directory.CreateTempSubdirectory("csf-inactive")
                .FullName;

        var file
            = Path.Combine(
                directory,
                "Wrapped.cs");

        await File.WriteAllTextAsync(
            file,
            source);

        return await new FormatRunner(
            resolver: CsfConfigResolver.ForScope(
                [
                    file,
                ]))
            .FormatAsync(
                captureText: true,
                checkOnly: true,
                path: file,
                useWorkspace: false);
    }
}
