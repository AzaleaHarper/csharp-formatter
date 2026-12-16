using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Feature #150 Task 3 — the headline SAFETY payoff. Source generators commonly emit a
/// <em>partial</em> of a hand-written class that references the hand-written part's
/// <strong>private</strong> members (MVVM observable properties, regex, etc.). Task 1 folds
/// the SDK's pre-emitted generated partial into the per-project compilation as read-only
/// semantic context, so a rewrite on the hand-written file can SEE that the private member is
/// used by the (otherwise invisible) generated partial.
/// </summary>
/// <remarks>
/// <para>
/// Design doc § 3 frames the unused-private-member removal rule as the one rule that removes
/// code on absence-of-usage, and #150 as the upgrade that makes it safe on generator-heavy
/// code. <strong>As of this commit csf ships NO such removal rule</strong> — the safe-cleanup
/// initiative shipped redundant-cast / unused-using / null-forgiving / etc. but never a
/// member-removal rule (see <c>SemanticRewriterPipeline.AllRuleFactories</c>: 20 factories,
/// none remove a member). So these tests assert TWO things:
/// </para>
/// <list type="number">
/// <item>The full rewrite pipeline KEEPS the private member used only by a generated partial —
/// the user-visible safety guarantee, which holds today.</item>
/// <item>The genuine #150 deliverable underneath it: the generated partial's reference to the
/// hand-written private member RESOLVES in the loaded compilation (no CS0103) — i.e. the
/// read-only generated context is wired in, so any FUTURE absence-based member-removal rule
/// would see the use and keep the member. This is the positive semantic fact #150 establishes;
/// it is what makes the headline guarantee non-vacuous.</item>
/// </list>
/// <para>
/// Mirrors <see cref="FormatRunnerGeneratedCacheTests"/>'s harness exactly: a restored project
/// with a non-stale obj/project.assets.json, a generated file at the SDK's
/// EmitCompilerGeneratedFiles layout, the real <see cref="ProjectLoader"/>, and the
/// load→publish-in-caller-context→FormatRunner thread (the AsyncLocal workspace state does NOT
/// flow back out of an awaited callee, so the workspace is published synchronously here).
/// </para>
/// </remarks>
// Serialized via ActiveWorkspaceCollection: these tests publish the process-global
// SemanticModelProvider workspace and must not overlap other readers (see #186).
[Collection("ActiveWorkspace")]
public sealed class GeneratedPartialSafetyTests
{
    // The genuine #150 deliverable, asserted directly on the loaded compilation: the generated
    // partial's reference to the hand-written PRIVATE field binds to that field (no CS0103),
    // and a reference search rooted at the field symbol finds the use inside the generated
    // tree. This is the positive semantic fact an absence-based member-removal rule would
    // consult — the property that makes the headline keep-it guarantee non-vacuous. WITHOUT
    // Task 1 (generated tree absent from the compilation) the generated partial would not be in
    // the compilation at all and this use would be invisible.
    [Fact]
    public void A_Generated_Partials_Use_Of_A_Hand_Written_Private_Member_Resolves_In_The_Compilation()
    {
        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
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
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .NotNull(
                    loadResult.Model);

            var cSharpCompilation
                = loadResult
                    .Model
                    .Compilations
                    .Single()
                    .Compilation;

            // The generated tree is part of the compilation (Task 1), keyed by its obj/ path.
            var syntaxTree
                = cSharpCompilation
                    .SyntaxTrees
                    .Single(
                        tree =>
                            tree
                                .FilePath
                                .Contains(
                                    $"{Path.DirectorySeparatorChar}generated{Path.DirectorySeparatorChar}",
                                    StringComparison.Ordinal));

            var semanticModel
                = cSharpCompilation
                    .GetSemanticModel(
                        syntaxTree);

            // `_seed` inside the generated partial does NOT dangle (no CS0103) — it binds to
            // the hand-written part's private field. This is exactly the fact #150 makes
            // available to a removal rule.
            Assert
                .DoesNotContain(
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
                        identifierName =>
                            identifierName.Identifier.ValueText == "_seed");

            var iSymbol
                = semanticModel
                    .GetSymbolInfo(
                        identifierNameSyntax)
                    .Symbol;

            Assert
                .NotNull(
                    iSymbol);

            Assert
                .Equal(
                    "N.C._seed",
                    iSymbol.ToDisplayString());

            Assert
                .Equal(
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

    // Staleness-is-conservative (design doc § 2): a generated partial referencing a hand-written
    // private field, formatted through the full pipeline, must (a) keep the field and (b) leave
    // the hand-written file compiling against the generated tree with NO net-new CS errors. We
    // prove (b) by rebuilding a CSharpCompilation from the formatted hand-written text plus the
    // generated tree and asserting it carries no error the original (pre-format) pair did not —
    // worst case csf is more/less conservative, never wrong output.
    [Fact]
    public async Task A_Generated_Reference_To_A_Private_Field_Yields_No_Wrong_Rewrite()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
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
            Assert
                .Contains(
                    "_x",
                    formattedText);

            // The formatted hand-written file still compiles against the generated tree with no
            // net-new errors versus the original hand-written + generated pair.
            Assert
                .True(
                    CompilesWithNoNewErrors(
                        formattedHandWritten: formattedText,
                        generatedSource: generatedSource,
                        originalHandWritten: handWrittenSource));
        }
        finally
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null,
                    workspaceFingerprint: null);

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
        => CSharpCompilation
            .Create(
                assemblyName: "StalenessProbe",
                options: new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary),
                references: [
                    MetadataReference
                        .CreateFromFile(
                            typeof(object)
                                .Assembly
                                .Location)
                ],
                syntaxTrees: [
                    CSharpSyntaxTree
                        .ParseText(
                            handWritten),
                    CSharpSyntaxTree
                        .ParseText(
                            generatedSource)
                ])
            .GetDiagnostics()
            .Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Id)
            .ToHashSet();

    // The headline case: a hand-written `partial class C` whose private field `_seed` is used
    // ONLY by a visible generated partial. With the generated partial in the compilation
    // (#150 Task 1), the full pipeline must KEEP `_seed` — removing it would break the
    // generated partial's `Read() => _seed`.
    [Fact]
    public async Task A_Private_Field_Used_Only_By_A_Visible_Generated_Partial_Is_Kept()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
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

            // `_seed` is KEPT — no rule removes the private field, and (per the next test) the
            // generated partial's use of it is visible to the compilation, so even a future
            // absence-based removal rule would keep it. A failure here would mean a rule
            // removed `_seed` without consulting the generated tree — a real #150 gap.
            Assert
                .Contains(
                    "_seed",
                    formattedText);
        }
        finally
        {
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null,
                    workspaceFingerprint: null);

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    // Mirrors FormatRunnerGeneratedCacheTests.WriteRestoredProject: a project plus a minimal
    // non-stale obj/project.assets.json so the loader treats it as already restored, plus a
    // .git marker so FormatCache is live (not strictly needed here — these tests run the
    // pipeline without a poisoned cache — but kept identical to the sibling fixture).
    private static void WriteRestoredProject(
        string projectDirectory)
    {
        var projectPath
            = Path
                .Combine(
                    projectDirectory,
                    "App.csproj");

        File
            .WriteAllText(
                projectPath,
                """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        projectDirectory,
                        ".git"));

        var directoryInfo
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            projectDirectory,
                            "obj"));

        var assetsPath
            = Path
                .Combine(
                    directoryInfo.FullName,
                    "project.assets.json");

        File
            .WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": { "App.Generators/1.0.0": { "type": "package", "path": "app.generators/1.0.0", "files": [ "analyzers/dotnet/cs/App.Generators.dll" ] } }, "packageFolders": {} }""");

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));
    }

    // Writes the generated file at the SDK's EmitCompilerGeneratedFiles layout
    // (obj/Debug/net9.0/generated/<gen-asm>/<gen-asm>/<hint>) — mirrors
    // FormatRunnerGeneratedCacheTests.WriteGeneratedSourceFile.
    private static void WriteGeneratedSourceFile(
        string projectDirectory,
        string source)
    {
        Directory
            .CreateDirectory(
                Path
                    .GetDirectoryName(
                        GeneratedFilePath(
                            projectDirectory))!);

        File
            .WriteAllText(
                GeneratedFilePath(
                    projectDirectory),
                source);
    }

    // The real obj path the generated partial lives at.
    private static string GeneratedFilePath(
        string projectDirectory)
        => Path
            .Combine(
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
            = Path
                .Combine(
                    projectDirectory,
                    "C.cs");

        File
            .WriteAllText(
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
            = await ParameterReorderPrePass
                .RunAsync(
                    [
                        handWrittenPath
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

        SemanticModelProvider
            .SetActiveWorkspace(
                hasGeneratedTrees: prePassResult
                    .WorkspaceModel
                    ?.HasGeneratedTrees
                    ?? false,
                workspace: prePassResult.WorkspaceModel,
                workspaceFingerprint: prePassResult.WorkspaceFingerprint);

        var formatResult
            = await new FormatRunner()
                .FormatAsync(
                    captureText: true,
                    checkOnly: false,
                    path: handWrittenPath,
                    useWorkspace: true);

        Assert
            .NotNull(
                formatResult.FormattedText);

        return formatResult
            .FormattedText;
    }
}
