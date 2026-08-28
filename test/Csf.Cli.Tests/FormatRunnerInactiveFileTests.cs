using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A whole-file <c>#if SYMBOL</c> wrap parses cleanly as an EMPTY compilation
/// unit plus disabled trivia, so the formatter has nothing to format — and
/// until 2026-08-28 it said nothing about it (23 id files under
/// <c>#if QA_TOOLS</c> never met a single rule, found via the unformatted-ctor
/// report). The skip must be loud (#306 tracks configuration-aware formatting).
/// </summary>
public sealed class FormatRunnerInactiveFileTests
{
    [Fact]
    public async Task Partially_Inactive_File_Formats_Normally()
    {
        // Negative control: a file with an ACTIVE body and an inactive
        // region is formatted (no inactive-file skip).
        var directory
            = Directory
                .CreateTempSubdirectory(
                    "csf-inactive")
                .FullName;

        var file
            = Path
                .Combine(
                    directory,
                    "Partial.cs");

        await File
            .WriteAllTextAsync(
                file,
                """
            namespace Foo;

            public class Bar
            {
            #if QA_TOOLS
                public int Hidden = 1;
            #endif
                public int Value = 1;
            }
            """);

        var result
            = await new FormatRunner(
                cache: null,
                resolver: CsfConfigResolver
                    .ForScope(
                        [
                            file
                        ]))
                .FormatAsync(
                    checkOnly: true,
                    path: file,
                    useWorkspace: false);

        Assert
            .DoesNotContain(
                result.Warnings,
                warning => warning.Contains("entire body is inactive"));
    }

    [Fact]
    public async Task Whole_File_If_Wrap_Reports_A_Loud_Skip()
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
                """
            #if QA_TOOLS
            namespace Foo;

            public class Bar
            {
                public int Value = 1;
            }
            #endif
            """);

        var result
            = await new FormatRunner(
                cache: null,
                resolver: CsfConfigResolver
                    .ForScope(
                        [
                            file
                        ]))
                .FormatAsync(
                    checkOnly: true,
                    path: file,
                    useWorkspace: false);

        Assert
            .Equal(
                FormatStatus.NoChange,
                result.Status);

        Assert
            .Contains(
                result.Warnings,
                warning => warning.Contains("entire body is inactive"));
    }
}
