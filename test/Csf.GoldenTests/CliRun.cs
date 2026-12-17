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
/// The spec's examples (<see cref="SpecExamplesTests"/>) go through the same two paths, via
/// <see cref="FormatTextAsync"/>.
/// </remarks>
internal static class CliRun
{
    /// <summary>
    /// The project a <c>workspace</c> spec example is formatted in: the same shape as the
    /// <c>Case.csproj</c> of a project-backed golden case.
    /// </summary>
    private const string ExampleProject
        = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>

            """;

    static CliRun()
        => RunConsole.Install();

    /// <summary>
    /// Copies <paramref name="sourcePath"/> (and the case's project, when it has one) into a
    /// folder of its own, runs csf over it, and returns the formatted text without a BOM.
    /// </summary>
    public static Task<string> FormatAsync(
        string caseDir,
        string sourcePath)
        => FormatInOwnFolderAsync(
            tempDir =>
                {
                    File
                        .Copy(
                            sourcePath,
                            Path
                                .Combine(
                                    tempDir,
                                    "Case.cs"));

                    var project
                        = Path
                            .Combine(
                                caseDir,
                                "Case.csproj");

                    if (File
                        .Exists(
                            project))
                    {
                        File
                            .Copy(
                                project,
                                Path
                                    .Combine(
                                        tempDir,
                                        "Case.csproj"));
                    }
                });

    /// <summary>
    /// Writes <paramref name="source"/> as a file in a folder of its own, with a project
    /// around it when <paramref name="inProject"/> is set, runs csf over it, and returns
    /// the formatted text without a BOM.
    /// </summary>
    public static Task<string> FormatTextAsync(
        bool inProject,
        string source)
        => FormatInOwnFolderAsync(
            tempDir =>
                {
                    File
                        .WriteAllText(
                            Path
                                .Combine(
                                    tempDir,
                                    "Case.cs"),
                            source);

                    if (inProject)
                    {
                        File
                            .WriteAllText(
                                Path
                                    .Combine(
                                        tempDir,
                                        "Case.csproj"),
                                ExampleProject);
                    }
                });

    // The shared run: populate fills the temp folder with Case.cs (and Case.csproj when the
    // run is a project's), csf formats Case.cs as the CLI would, and the folder is deleted.
    private static async Task<string> FormatInOwnFolderAsync(
        Action<string> populate)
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

            populate(
                tempDir);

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

            using (RunConsole
                .Use(
                    error,
                    output))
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
                '﻿')
            ? text[1..]
            : text;
}
