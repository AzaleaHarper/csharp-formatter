using Csf.Cli;
using Xunit;

namespace Csf.GoldenTests;

/// <summary>
/// Formats a golden case's file as <c>csf &lt;file&gt;</c> does, in this process: the same
/// in-process run the CLI makes, so a golden asserts what the CLI writes and nothing the CLI
/// cannot write (audit GLD, 2026-12-13: a test-only reorder pre-pass made 18 goldens differ
/// from the CLI's output for the same input).
/// </summary>
/// <remarks>
/// A case folder holding a <c>Case.csproj</c> is formatted inside that project, as a file of
/// a project is: the whole-set parameter and member reorders run, and so do the rules a
/// sound workspace gates, unused-member removal among them. A case without one is formatted
/// as the CLI formats a file in no project: bound against the BCL alone, with no reorder.
/// </remarks>
internal static class CliRun
{
    static CliRun()
        => RunConsole.Install();

    /// <summary>
    /// Copies <paramref name="sourcePath"/> (and the case's project, when it has one) into a
    /// folder of its own, runs csf over it, and returns the formatted text without a BOM.
    /// </summary>
    public static async Task<string> FormatAsync(
        string caseDir,
        string sourcePath)
    {
        var tempDir
            = Directory
                .CreateTempSubdirectory(
                    "csf-golden-")
                .FullName;

        try
        {
            var tempPath
                = Path
                    .Combine(
                        tempDir,
                        "Case.cs");

            File
                .Copy(
                    sourcePath,
                    tempPath);

            var project
                = Path
                    .Combine(
                        caseDir,
                        "Case.csproj");

            if (File.Exists(project))
            {
                File
                    .Copy(
                        project,
                        Path
                            .Combine(
                                tempDir,
                                "Case.csproj"));
            }

            // The case's own root: no .editorconfig above the temp folder reaches it.
            await File
                .WriteAllTextAsync(
                    Path
                        .Combine(
                            tempDir,
                            ".editorconfig"),
                    "root = true\n");

            StringWriter error
                = new();

            StringWriter output
                = new();

            int exitCode;

            using (RunConsole.Use(error, output))
            {
                exitCode
                    = await Program
                        .RunInProcessAsync(
                            CommandLineOptions
                                .Parse(
                                    [
                                        "--no-daemon",
                                        tempPath
                                    ]),
                            [
                                tempPath
                            ]);
            }

            Assert
                .True(
                    exitCode == 0,
                    $"csf exited {exitCode}\n{output}{error}");

            return StripBom(
                await File
                    .ReadAllTextAsync(
                        tempPath));
        }
        finally
        {
            Directory
                .Delete(
                    tempDir,
                    recursive: true);
        }
    }

    public static string StripBom(
        string text)
        => text
            .StartsWith(
                '\ufeff')
            ? text[1..]
            : text;
}
