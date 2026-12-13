using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// 2026-12-13, on a larger codebase: folders linked back into the tree handed csf every
/// file in them twice. The parameter reorder rewrote an interface, its implementation and
/// the calls through their real paths; each copy reached through a link was then formatted
/// from its original text and written over that, and the build broke (CS0535: the class no
/// longer implemented the interface; CS1503: calls in the old order). This runs the path
/// <c>Main</c> takes: discovery, then the in-process format with both reorders on. Whether
/// a copy's write lands after the reorder's depends on timing (on that codebase it did for
/// some files and not others), so the test asks for both: each file in the set once (the
/// old walk returned six paths here) and the reorder holding in every file.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class LinkedFolderReorderTests
{
    [Fact]
    public async Task A_Parameter_Reorder_Holds_When_A_Folder_Is_Linked_Back_Into_The_Tree()
    {
        // Symbolic links need no privileges on Linux and macOS.
        if (!OperatingSystem.IsLinux()
            && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var root
            = Directory
                .CreateTempSubdirectory(
                    "csf-linked-reorder-")
                .FullName;

        try
        {
            var project
                = Path
                    .Combine(
                        root,
                        "Orchard");

            Directory
                .CreateDirectory(
                    project);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            project,
                            "Orchard.csproj"),
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            project,
                            "IHarvest.cs"),
                    "namespace Orchard { public interface IHarvest { int Plan(int width, int height, int alpha); } }");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            project,
                            "Harvest.cs"),
                    "namespace Orchard { public class Harvest : IHarvest { public int Plan(int width, int height, int alpha) => width - height + alpha; } }");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            project,
                            "Picker.cs"),
                    "namespace Orchard { public class Picker { public int Pick(IHarvest harvest) => harvest.Plan(1, 2, 3); } }");

            Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            root,
                            "linked"));

            Directory
                .CreateSymbolicLink(
                    Path
                        .Combine(
                            root,
                            "linked",
                            "orchard"),
                    Path
                        .Combine(
                            "..",
                            "Orchard"));

            var files
                = FileDiscovery
                    .Discover(
                        [
                            root
                        ])
                    .ToList();

            var exitCode
                = await Program
                    .RunInProcessAsync(
                        CommandLineOptions
                            .Parse(
                                [
                                    "--no-daemon",
                                    "--no-cache",
                                    root
                                ]),
                        files);

            Assert
                .Equal(
                    0,
                    exitCode);

            Assert
                .Contains(
                    "Plan(intalpha,intheight,intwidth)",
                    Squeezed(
                        project,
                        "IHarvest.cs"));

            Assert
                .Contains(
                    "Plan(intalpha,intheight,intwidth)",
                    Squeezed(
                        project,
                        "Harvest.cs"));

            Assert
                .Contains(
                    ".Plan(3,2,1)",
                    Squeezed(
                        project,
                        "Picker.cs"));

            Assert
                .Equal(
                    3,
                    files.Count);
        }
        finally
        {
            Directory
                .Delete(
                    root,
                    recursive: true);
        }
    }

    private static string Squeezed(
        string directory,
        string name)
        => string
            .Concat(
                File
                    .ReadAllText(
                        Path
                            .Combine(
                                directory,
                                name))
                    .Where(
                        character =>
                            !char
                                .IsWhiteSpace(
                                    character)));
}
