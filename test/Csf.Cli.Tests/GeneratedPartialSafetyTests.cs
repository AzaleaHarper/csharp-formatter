using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Source generators commonly emit a <em>partial</em> of a hand-written class that uses the
/// hand-written part's <strong>private</strong> members (MVVM observable properties, regex, etc.).
/// csf folds the SDK's pre-emitted generated partial into the project compilation as read-only
/// semantic context, so a rewrite of the hand-written file can SEE that use.
/// </summary>
/// <remarks>
/// <para>
/// The unused-private-member rule removes code on absence of usage, so these tests assert two
/// things:
/// </para>
/// <list type="number">
/// <item>The full rewrite pipeline KEEPS a private member used only by a generated partial.</item>
/// <item>Underneath that, the generated partial's reference to the hand-written private member
/// RESOLVES in the loaded compilation (no CS0103): the fact that makes the first guarantee
/// non-vacuous.</item>
/// </list>
/// <para>
/// The harness: a restored project with a non-stale obj/project.assets.json, a generated file at
/// the SDK's EmitCompilerGeneratedFiles layout, the real <see cref="ProjectLoader"/>, and the
/// workspace published synchronously in the caller's context (the AsyncLocal workspace state
/// does NOT flow back out of an awaited callee).
/// </para>
/// </remarks>
// These tests publish the process-global SemanticModelProvider workspace, so they must not
// overlap its other readers.
[Collection("ActiveWorkspace")]
public sealed class GeneratedPartialSafetyTests
{
    // Asserted directly on the loaded compilation: the generated partial's reference to the
    // hand-written PRIVATE field binds to that field (no CS0103), and a reference search rooted at
    // the field symbol finds the use inside the generated tree. This is the fact an absence-based
    // removal rule consults; without the generated tree in the compilation the use would be
    // invisible.
    [Fact]
    public void A_Generated_Partials_Use_Of_A_Hand_Written_Private_Member_Resolves_In_The_Compilation()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory(
                prefix: "csf-gen-partial-resolve-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace N; public partial class C { public int Read() => _seed; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName,
                    source: """namespace N; public partial class C { private int _seed = 1; public int Pub() => 0; }""");

            var loadResult
                = ProjectLoader.Load(
                    [
                        handWrittenPath,
                    ]);

            Assert.NotNull(
                loadResult.Model);

            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation;

            // The generated tree is part of the compilation, keyed by its obj/ path.
            var syntaxTree
                = cSharpCompilation
                    .SyntaxTrees
                    .Single(
                        tree => tree
                            .FilePath
                            .Contains(
                                $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                                StringComparison.Ordinal));

            var semanticModel
                = cSharpCompilation
                    .GetSemanticModel(
                        syntaxTree);

            // `_seed` inside the generated partial does NOT dangle (no CS0103): it binds to the
            // hand-written part's private field.
            Assert.DoesNotContain(
                semanticModel.GetDiagnostics(),
                diagnostic => diagnostic.Id == "CS0103");

            // Resolve the `_seed` reference in the generated tree to a symbol and assert it is
            // the hand-written private field (positive proof, not absence).
            var identifierNameSyntax
                = syntaxTree
                    .GetRoot()
                    .DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Single(
                        identifierName => identifierName
                            .Identifier
                            .ValueText
                            == "_seed");

            var iSymbol
                = semanticModel
                    .GetSymbolInfo(
                        identifierNameSyntax)
                    .Symbol;

            Assert.NotNull(
                iSymbol);

            Assert.Equal(
                "N.C._seed",
                iSymbol.ToDisplayString());

            Assert.Equal(
                Accessibility.Private,
                iSymbol.DeclaredAccessibility);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A generated partial referencing a hand-written private field, formatted through the full
    // pipeline, must keep the field and leave the hand-written file compiling against the
    // generated tree with no error the original pair lacked: at worst csf is more or less
    // conservative, never wrong.
    [Fact]
    public async Task A_Generated_Reference_To_A_Private_Field_Yields_No_Wrong_Rewrite()
    {
        SemanticModelProvider.SetActiveWorkspace(
            workspace: null);

        var directoryInfo
            = Directory.CreateTempSubdirectory(
                prefix: "csf-gen-partial-stale-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            const string generatedSource
                = "namespace N; public partial class C { public int R() => _x; }";

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: generatedSource);

            const string handWrittenSource
                = "namespace N; public partial class C { private int _x = 1; }";

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName,
                    source: handWrittenSource);

            var formattedText
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            // The private field is kept (its only consumer is the generated partial).
            Assert.Contains(
                "_x",
                formattedText);

            // The formatted hand-written file still compiles against the generated tree with no
            // net-new errors versus the original hand-written + generated pair.
            Assert.True(
                CompilesWithNoNewErrors(
                    formattedHandWritten: formattedText,
                    generatedSource: generatedSource,
                    originalHandWritten: handWrittenSource));
        }
        finally
        {
            SemanticModelProvider.SetActiveWorkspace(
                workspace: null);

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Compiles {handWritten + generated} twice — once with the ORIGINAL hand-written text and
    // once with the FORMATTED hand-written text — and returns true iff the formatted build
    // introduces no error id the original build did not already have. Equal-or-fewer errors is
    // the "never wrong output" guarantee; a baseline error (e.g. a missing reference in this
    // bare compilation) is tolerated as long as formatting did not ADD one.
    private static bool CompilesWithNoNewErrors(
        string formattedHandWritten,
        string generatedSource,
        string originalHandWritten)
    {
        var newErrorIds
            = ErrorIds(
                generatedSource,
                formattedHandWritten);

        var baselineErrorIds
            = ErrorIds(
                generatedSource,
                originalHandWritten);

        return !newErrorIds
            .Except(
                baselineErrorIds)
            .Any();
    }

    private static HashSet<string> ErrorIds(
        string generatedSource,
        string handWritten)
        => CSharpCompilation.Create(
            assemblyName: "StalenessProbe",
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary),
            references: [
                MetadataReference.CreateFromFile(
                    typeof(object)
                        .Assembly
                        .Location),
            ],
            syntaxTrees: [
                CSharpSyntaxTree.ParseText(
                    handWritten),
                CSharpSyntaxTree.ParseText(
                    generatedSource),
            ])
            .GetDiagnostics()
            .Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(
                diagnostic => diagnostic.Id)
            .ToHashSet();

    // A hand-written `partial class C` whose private field `_seed` is used ONLY by a visible
    // generated partial: the full pipeline must KEEP `_seed`, or the generated partial's
    // `Read() => _seed` breaks.
    [Fact]
    public async Task A_Private_Field_Used_Only_By_A_Visible_Generated_Partial_Is_Kept()
    {
        SemanticModelProvider.SetActiveWorkspace(
            workspace: null);

        var directoryInfo
            = Directory.CreateTempSubdirectory(
                prefix: "csf-gen-partial-keep-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            // The generated partial references the hand-written part's PRIVATE field.
            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace N; public partial class C { public int Read() => _seed; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName,
                    source: """namespace N; public partial class C { private int _seed = 1; public int Pub() => 0; }""");

            var formattedText
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            // `_seed` is KEPT: losing it would mean a rule removed it without consulting the generated
            // tree.
            Assert.Contains(
                "_seed",
                formattedText);
        }
        finally
        {
            SemanticModelProvider.SetActiveWorkspace(
                workspace: null);

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // A project plus a minimal non-stale obj/project.assets.json so the loader treats it as
    // already restored, plus a .git marker so the folder is a repository root.
    private static void WriteRestoredProject(
        string projectDirectory)
    {
        var projectPath
            = Path.Combine(
                projectDirectory,
                "App.csproj");

        File.WriteAllText(
            projectPath,
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);

        Directory.CreateDirectory(
            Path.Combine(
                projectDirectory,
                ".git"));

        var directoryInfo
            = Directory.CreateDirectory(
                Path.Combine(
                    projectDirectory,
                    "obj"));

        var assetsPath
            = Path.Combine(
                directoryInfo.FullName,
                "project.assets.json");

        File.WriteAllText(
            assetsPath,
            """{ "targets": { "net9.0": {} }, "libraries": { "App.Generators/1.0.0": { "type": "package", "path": "app.generators/1.0.0", "files": [ "analyzers/dotnet/cs/App.Generators.dll" ] } }, "packageFolders": {} }""");

        File.SetLastWriteTimeUtc(
            assetsPath,
            File.GetLastWriteTimeUtc(
                projectPath)
                .AddMinutes(
                    1));
    }

    // Writes the generated file at the SDK's EmitCompilerGeneratedFiles layout
    // (obj/Debug/net9.0/generated/<gen-asm>/<gen-asm>/<hint>).
    private static void WriteGeneratedSourceFile(
        string projectDirectory,
        string source)
    {
        Directory.CreateDirectory(
            Path.GetDirectoryName(
                GeneratedFilePath(
                    projectDirectory))!);

        File.WriteAllText(
            GeneratedFilePath(
                projectDirectory),
            source);
    }

    // The real obj path the generated partial lives at.
    private static string GeneratedFilePath(
        string projectDirectory)
        => Path.Combine(
            projectDirectory,
            "obj",
            "Debug",
            "net9.0",
            "generated",
            "App.Generators",
            "App.Generators",
            "C.g.cs");

    private static string WriteHandWritten(
        string projectDirectory,
        string source)
    {
        var handWrittenPath
            = Path.Combine(
                projectDirectory,
                "C.cs");

        File.WriteAllText(
            handWrittenPath,
            source);

        return handWrittenPath;
    }

    // Loads the workspace for the file via the real pre-pass, publishes it in THIS context
    // (the AsyncLocal write does not flow out of the awaited LoadWorkspaceAsync), and runs the
    // full FormatRunner pipeline capturing the formatted text instead of writing it to disk.
    private static async Task<string> FormatViaFullPipelineAsync(
        string handWrittenPath)
    {
        var prePassResult
            = await ParameterReorderPrePass.RunAsync(
                [
                    handWrittenPath,
                ],
                memberReorderEnabled: true,
                parameterReorderEnabled: true);

        SemanticModelProvider.SetActiveWorkspace(
            workspace: prePassResult.WorkspaceModel);

        var formatResult
            = await new FormatRunner()
                .FormatAsync(
                    captureText: true,
                    checkOnly: false,
                    path: handWrittenPath,
                    useWorkspace: true);

        Assert.NotNull(
            formatResult.FormattedText);

        return formatResult.FormattedText;
    }
}
