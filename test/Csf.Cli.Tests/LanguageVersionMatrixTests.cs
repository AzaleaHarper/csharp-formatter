using System.Globalization;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// csf's output compiles at the C# version the project compiles at, for every version an
/// explicit <c>LangVersion</c> or a target framework's SDK default gives. One input in C# 7.0
/// syntax goes through the production path (the pre-pass, the active workspace, the runner) in
/// a project at each version. The output is compiled at that version against the host's
/// references and must carry no error, and each version-gated upgrade is there exactly when
/// the version allows it: a file-scoped namespace from C# 10, <c>is not null</c> and
/// <c>new()</c> from 9, the <c>default</c> literal and a switch expression from 8.
/// </summary>
public sealed class LanguageVersionMatrixTests
{
    private const string Input
        = """
        using System.Collections.Generic;

        namespace App
        {
            public sealed class Widget
            {
                private readonly List<int> _items = new List<int>();

                private int _fallback = default(int);

                public int Describe(object value, int kind)
                {
                    if (value != null)
                    {
                        _items.Add(kind);
                    }

                    switch (kind)
                    {
                        case 1:
                            return _fallback;
                        case 2:
                            return _items.Count;
                        default:
                            return -1;
                    }
                }
            }
        }

        """;

    private static IReadOnlyList<MetadataReference> PlatformReferences
        => ((string)AppContext
            .GetData(
                "TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(
                Path.PathSeparator)
            .Select(
                path => (MetadataReference)MetadataReference
                    .CreateFromFile(
                        path))
            .ToList();

    // The compile check has teeth: the output for the newest version, read at the oldest, is
    // refused, so a gate that let a feature through would fail the row above.
    [Fact]
    public async Task The_Newest_Output_Does_Not_Compile_At_The_Oldest_Version()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-langver-teeth-");

        try
        {
            var formatted
                = await FormatThroughTheProductionPath(
                    WriteProject(
                        directory: directoryInfo
                            .FullName,
                        langVersion: null,
                        targetFrameworks: "net11.0"));

            Assert
                .NotEmpty(
                    Errors(
                        formatted,
                        LanguageVersion.CSharp7_3));
        }
        finally
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null);

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // The target framework(s); the LangVersion, null for the SDK's default; the version the
    // project compiles at. A multi-targeting project compiles every file at each framework's
    // version, so the lowest governs what csf may emit.
    [Theory]
    [InlineData(
        "net11.0",
        "7.3",
        "7.3")]
    [InlineData(
        "net11.0",
        "8",
        "8")]
    [InlineData(
        "net11.0",
        "9",
        "9")]
    [InlineData(
        "net11.0",
        "10",
        "10")]
    [InlineData(
        "net11.0",
        "11",
        "11")]
    [InlineData(
        "net11.0",
        "12",
        "12")]
    [InlineData(
        "net11.0",
        "13",
        "13")]
    [InlineData(
        "net11.0",
        "14",
        "14")]
    [InlineData(
        "net11.0",
        "15",
        "15")]
    [InlineData(
        "net11.0",
        "latest",
        "15")]
    [InlineData(
        "net11.0",
        "preview",
        "preview")]
    [InlineData(
        "net11.0",
        null,
        "15")]
    [InlineData(
        "net10.0",
        null,
        "14")]
    [InlineData(
        "net9.0",
        null,
        "13")]
    [InlineData(
        "net8.0",
        null,
        "12")]
    [InlineData(
        "net6.0",
        null,
        "10")]
    [InlineData(
        "netstandard2.1",
        null,
        "8")]
    [InlineData(
        "netstandard2.0",
        null,
        "7.3")]
    [InlineData(
        "net48",
        null,
        "7.3")]
    [InlineData(
        "net11.0;netstandard2.0",
        null,
        "7.3")]
    public async Task The_Output_Compiles_At_The_Projects_Version_And_Upgrades_Only_What_It_Allows(
        string targetFrameworks,
        string? langVersion,
        string compilesAt)
    {
        Assert
            .True(
                LanguageVersionFacts
                    .TryParse(
                        compilesAt,
                        out var version));

        var major
            = compilesAt == "preview"
                ? int.MaxValue
                : (int)decimal
                    .Parse(
                        compilesAt,
                        CultureInfo.InvariantCulture);

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-langver-");

        try
        {
            var sourcePath
                = WriteProject(
                    directoryInfo
                        .FullName,
                    langVersion,
                    targetFrameworks);

            // The fixture itself compiles at every version of the matrix.
            AssertCompiles(
                Input,
                version,
                "the input");

            var formatted
                = await FormatThroughTheProductionPath(
                    sourcePath);

            AssertCompiles(
                formatted,
                version,
                $"csf's output for a project at C# {compilesAt}");

            AssertUpgrade(
                major >= 10,
                "a file-scoped namespace",
                formatted,
                "namespace App;");

            AssertUpgrade(
                major >= 9,
                "the not pattern",
                formatted,
                "is not null");

            AssertUpgrade(
                major >= 9,
                "a target-typed new",
                formatted,
                "= new();");

            AssertUpgrade(
                major >= 8,
                "the default literal",
                formatted,
                "= default;");

            AssertUpgrade(
                major >= 8,
                "a switch expression",
                formatted,
                "kind switch");
        }
        finally
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null);

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A restored project: the project file, a fabricated assets file newer than it (one target
    // per framework), a root .editorconfig and the input as Program.cs.
    private static string WriteProject(
        string directory,
        string? langVersion,
        string targetFrameworks)
    {
        var frameworks
            = targetFrameworks
                .Split(
                    ';');

        var frameworkElement
            = frameworks.Length == 1
                ? $"<TargetFramework>{targetFrameworks}</TargetFramework>"
                : $"<TargetFrameworks>{targetFrameworks}</TargetFrameworks>";

        var langVersionElement
            = langVersion is null
                ? ""
                : $"<LangVersion>{langVersion}</LangVersion>";

        var projectPath
            = Path
                .Combine(
                    directory,
                    "App.csproj");

        File
            .WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    {frameworkElement}
                    {langVersionElement}
                  </PropertyGroup>
                </Project>
                """);

        var assetsPath
            = Path
                .Combine(
                    Directory
                        .CreateDirectory(
                            Path
                                .Combine(
                                    directory,
                                    "obj"))
                        .FullName,
                    "project.assets.json");

        var targets
            = string
                .Join(
                    ", ",
                    frameworks
                        .Select(
                            framework => $"\"{framework}\": {{}}"));

        File
            .WriteAllText(
                assetsPath,
                $$"""{ "targets": { {{targets}} }, "libraries": {}, "packageFolders": {} }""");

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));

        File
            .WriteAllText(
                Path
                    .Combine(
                        directory,
                        ".editorconfig"),
                "root = true\n");

        var sourcePath
            = Path
                .Combine(
                    directory,
                    "Program.cs");

        File
            .WriteAllText(
                sourcePath,
                Input);

        return sourcePath;
    }

    private static void AssertCompiles(
        string text,
        LanguageVersion version,
        string what)
    {
        var errors
            = Errors(
                text,
                version);

        Assert
            .True(
                errors.Count == 0,
                $"{what} does not compile at {version}:\n{string.Join("\n", errors)}\n{text}");
    }

    private static List<string> Errors(
        string text,
        LanguageVersion version)
        => CSharpCompilation
            .Create(
                "Matrix",
                [
                    CSharpSyntaxTree
                        .ParseText(
                            text,
                            CSharpParseOptions
                                .Default
                                .WithLanguageVersion(
                                    version))
                ],
                PlatformReferences,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary))
            .GetDiagnostics()
            .Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(
                diagnostic => diagnostic
                    .ToString())
            .ToList();

    // The CLI's own sequence: the pre-pass loads the workspace, the caller publishes it, and
    // the runner formats the file in it. The workspace must have loaded, or the gates fall to
    // the single-file defaults and the row proves nothing about the project's version.
    private static async Task<string> FormatThroughTheProductionPath(
        string sourcePath)
    {
        var prePassResult
            = await ParameterReorderPrePass
                .RunAsync(
                    [
                        sourcePath
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

        Assert
            .NotNull(
                prePassResult
                    .WorkspaceModel);

        SemanticModelProvider
            .SetActiveWorkspace(
                prePassResult
                    .WorkspaceModel,
                prePassResult
                    .DeadCandidateFiles,
                prePassResult
                    .WorkspaceModel
                    .IsFullySound);

        var formatResult
            = await new FormatRunner(
                resolver: CsfConfigResolver
                    .ForScope(
                        [
                            sourcePath
                        ]))
                .FormatAsync(
                    captureText: true,
                    checkOnly: false,
                    path: sourcePath,
                    useWorkspace: true);

        Assert
            .Null(
                formatResult
                    .ErrorMessage);

        Assert
            .NotNull(
                formatResult
                    .FormattedText);

        return formatResult
            .FormattedText;
    }

    private static void AssertUpgrade(
        bool allowed,
        string feature,
        string formatted,
        string syntax)
    {
        var present
            = formatted
                .Contains(
                    syntax,
                    StringComparison.Ordinal);

        Assert
            .True(
                present == allowed,
                allowed
                    ? $"{feature} was allowed but not emitted:\n{formatted}"
                    : $"{feature} was emitted where the version forbids it:\n{formatted}");
    }
}
