using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>unused_private_member</c> keeps a private member that a string in ANOTHER project of the
/// run names: a test project reflects into the product by name
/// (<c>GetMethod("Secret", NonPublic | Static)</c>), a use no symbol reference and no string of
/// the product's own compilation shows. Publishes a two-project workspace (Lib declares
/// <c>Secret</c>, App names it) and formats Lib's file through the whole
/// <see cref="FormatRunner"/>, so the strings travel the way a run's do
/// (<see cref="SemanticModelProvider.CurrentWorkspaceStringValues"/>).
/// </summary>
/// <remarks>
/// Publishes the process-global active workspace, so it runs serialised under the assembly's
/// <c>ActiveWorkspace</c> collection (mirrors <see cref="FormatRunnerMultiTfmRemovalSafetyCacheTests"/>).
/// </remarks>
[Collection("ActiveWorkspace")]
public sealed class UnusedPrivateMemberRunStringsTests
    : IDisposable
{
    // Secret has no caller and no string of Lib names it; Helper is called only by Secret.
    private const string LibSource
        = "namespace Lib; public static class Plugin { public static string Name() => \"plugin\"; private static string Secret() => Helper(); private static string Helper() => \"found\"; }\n";

    public UnusedPrivateMemberRunStringsTests()
        => ClearWorkspace();

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        ClearWorkspace();
    }

    [Fact]
    public async Task Keeps_A_Private_Method_Another_Project_Of_The_Run_Names()
    {
        var formatted
            = await FormatLibBesideAsync(
                "namespace App; public static class Program { public static object? Find() => System.Type.GetType(\"Lib.Plugin, Lib\")?.GetMethod(\"Secret\", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static); }\n");

        Assert
            .Contains(
                "string Secret()",
                formatted);

        Assert
            .Contains(
                "string Helper()",
                formatted);
    }

    [Fact]
    public async Task Removes_A_Private_Method_No_Project_Of_The_Run_Names()
    {
        // The control: App names nothing of Lib's, so the rule removes Secret and Helper.
        var formatted
            = await FormatLibBesideAsync(
                "namespace App; public static class Program { public static string Find() => \"Other\"; }\n");

        Assert
            .DoesNotContain(
                "Secret",
                formatted);

        Assert
            .DoesNotContain(
                "Helper",
                formatted);
    }

    // Writes Lib/Plugin.cs and App/Program.cs under a temp repo, publishes a fully sound workspace
    // with one compilation per project, and returns Lib's file as the full pipeline formats it.
    private static async Task<string> FormatLibBesideAsync(
        string appSource)
    {
        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-run-strings-");

        try
        {
            Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            ".git"));

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            ".editorconfig"),
                    "root = true\n[*.cs]\ncsf_rule_unused_private_member = true\n");

            var libFile
                = WriteProjectFile(
                    "Plugin.cs",
                    "Lib",
                    directoryInfo.FullName,
                    LibSource);

            var appFile
                = WriteProjectFile(
                    "Program.cs",
                    "App",
                    directoryInfo.FullName,
                    appSource);

            SemanticModelProvider
                .SetActiveWorkspace(
                    new WorkspaceModel(
                        Compilations: [
                            ProjectCompilationFor(
                                libFile,
                                LibSource),
                            ProjectCompilationFor(
                                appFile,
                                appSource),
                        ],
                        FormattingScope: [
                            libFile
                        ],
                        Universe: [
                            libFile,
                            appFile
                        ]),
                    "fingerprint-two-projects",
                    isFullySound: true);

            var formatResult
                = await new FormatRunner(
                    cache: null,
                    resolver: CsfConfigResolver
                        .ForScope(
                            [
                                libFile
                            ]))
                    .FormatAsync(
                        captureText: true,
                        checkOnly: false,
                        path: libFile,
                        useWorkspace: true);

            Assert
                .NotNull(
                    formatResult.FormattedText);

            return formatResult
                .FormattedText;
        }
        finally
        {
            ClearWorkspace();

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    private static string WriteProjectFile(
        string name,
        string project,
        string root,
        string source)
    {
        var projectDirectory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            root,
                            project));

        var file
            = Path
                .Combine(
                    projectDirectory.FullName,
                    name);

        File
            .WriteAllText(
                file,
                source);

        return file;
    }

    // One project's compilation, parsing its one file under its real path so the workspace
    // lookups (keyed on the path) find it.
    private static ProjectCompilation ProjectCompilationFor(
        string file,
        string source)
        => new(
            FileSetCompilation
                .Create(
                    [
                        CSharpSyntaxTree
                            .ParseText(
                                source,
                                path: file)
                    ]),
            new ProjectFile(
                CompileFiles: [
                    file
                ],
                ConditionalDefineConstants: [],
                DefineConstants: [],
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Enable,
                ProjectFilePath: Path
                    .Combine(
                        Path
                            .GetDirectoryName(
                                file)!,
                        Path
                            .GetFileName(
                                Path
                                    .GetDirectoryName(
                                        file))
                            + ".csproj"),
                ProjectReferences: [],
                TargetFrameworks: [
                    new TargetFramework(
                        "net11.0")
                ]),
            new TargetFramework(
                "net11.0"));

    private static void ClearWorkspace()
        => SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
}
