using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Strings already cut into <c>+</c> pieces are re-cut to the indent csf gives them (spec
/// § 12), and <c>csf_rule_recut_string_pieces = false</c> switches that off.
/// </summary>
public sealed class StringPieceRecutRuleTests
{
    private const string Source
        = """
        namespace Demo;

        public class Messages
        {
            public void Report(bool verbose)
            {
                if (verbose)
                {
                    Write("The configuration file could not be found in any of the paths " +
                        "given on the command line, so the built-in defaults are used instead.");
                }

                Write("done");
            }

            private static void Write(string message)
            {
            }
        }

        """;

    [Fact]
    public async Task Pieces_Are_Recut_To_Fit_And_A_Second_Run_Changes_Nothing()
    {
        using TempDirectory directory
            = new();

        var file
            = directory
                .Write(
                    "Messages.cs",
                    Source);

        Assert
            .Equal(
                FormatStatus.Changed,
                (await FormatAsync(
                    file))
                    .Status);

        var formatted
            = await File
                .ReadAllTextAsync(
                    file);

        Assert
            .All(
                formatted
                    .Split(
                        '\n'),
                line => Assert
                    .True(
                        line.TrimEnd('\r').Length <= 80,
                        line));

        Assert
            .Contains(
                "+ \"built-in defaults are used instead.\");",
                formatted);

        Assert
            .Equal(
                FormatStatus.NoChange,
                (await FormatAsync(
                    file))
                    .Status);
    }

    [Fact]
    public async Task The_Rule_Switched_Off_Leaves_The_Pieces_As_Cut()
    {
        using TempDirectory directory
            = new();

        directory
            .Write(
                ".editorconfig",
                "root = true\n\n[*.cs]\ncsf_rule_recut_string_pieces = false\n");

        var file
            = directory
                .Write(
                    "Messages.cs",
                    Source);

        await FormatAsync(
            file);

        Assert
            .Contains(
                "+ \"given on the command line, so the built-in defaults are used instead.\");",
                await File
                    .ReadAllTextAsync(
                        file));
    }

    private static async Task<FormatResult> FormatAsync(
        string file)
        => await new FormatRunner(
            resolver: CsfConfigResolver
                .ForScope(
                    [
                        file,
                    ]))
            .FormatAsync(
                checkOnly: false,
                path: file,
                useWorkspace: false);

    private sealed class TempDirectory
        : IDisposable
    {
        private readonly DirectoryInfo _root
            = Directory
                .CreateTempSubdirectory(
                    "csf-recut-");

        public void Dispose()
            => _root
                .Delete(
                    recursive: true);

        public string Write(
            string relativePath,
            string text)
        {
            var path
                = Path
                    .Combine(
                        _root
                            .FullName,
                        relativePath);

            File
                .WriteAllText(
                    path,
                    text);

            return path;
        }
    }
}
