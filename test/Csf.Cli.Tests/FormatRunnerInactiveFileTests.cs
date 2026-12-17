using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// csf formats every <c>#if</c> branch (spec § 14): after the default configuration
/// (no symbols defined) it formats the file once per symbol set that turns on a branch
/// still off. A whole-file <c>#if SYMBOL</c> wrap, which parses as an EMPTY compilation
/// unit plus disabled trivia, is formatted that way too; until 2026-12-12 it was left
/// unformatted with a warning (#306: 23 files of one codebase under <c>#if FEATURE_X</c>). Only a body no
/// symbol set can turn on, or one that does not parse when on, is left as written, and
/// that is said.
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

        Assert
            .Contains(
                "    this is not C# {{{",
                result
                    .FormattedText);

        Assert
            .Contains(
                "    public int Value\n        = 1;",
                result
                    .FormattedText);

        Assert
            .Contains(
                result
                    .Warnings,
                warning => warning
                    .Contains(
                        "left the #if branches on under NEVER as written"));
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

        Assert
            .Contains(
                "    public int Hidden\n        = 1;",
                result
                    .FormattedText);

        Assert
            .Contains(
                "    public int Old()\n    {\n        return 1;\n    }",
                result
                    .FormattedText);

        Assert
            .Empty(
                result
                    .Warnings);

        var second
            = await FormatAsync(
                result
                    .FormattedText!);

        Assert
            .Equal(
                FormatStatus.NoChange,
                second
                    .Status);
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

        Assert
            .Contains(
                "    public int Value\n        = 1;",
                result
                    .FormattedText);

        Assert
            .DoesNotContain(
                result
                    .Warnings,
                warning => warning
                    .Contains(
                        "entire body is inactive"));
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

        Assert
            .Equal(
                FormatStatus.NoChange,
                result
                    .Status);

        Assert
            .Contains(
                result
                    .Warnings,
                warning => warning
                    .Contains(
                        "entire body is inactive"));
    }

    private static async Task<FormatResult> FormatAsync(
        string source)
    {
        var directory
            = Directory
                .CreateTempSubdirectory(
                    "csf-inactive")
                .FullName;

        var file
            = Path
                .Combine(
                    directory,
                    "Wrapped.cs");

        await File
            .WriteAllTextAsync(
                file,
                source);

        return await new FormatRunner(
            resolver: CsfConfigResolver
                .ForScope(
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
