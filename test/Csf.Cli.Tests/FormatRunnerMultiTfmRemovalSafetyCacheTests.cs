using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Finding 1 (#151 § 6): the nullable-sensitive removal rule <c>redundant_null_forgiving</c> is
/// <c>RuleScope.IntraFile</c>, so when no CrossFile rule is enabled the workspace fingerprint was
/// NOT folded into the per-file <see cref="FormatCache"/> key. But the rule's output now depends on
/// the file's OTHER per-TFM compilations AND on whether the project has a host-fallback TFM (the
/// floor, spec § 6) — so two workspace environments that hand a file identical bytes+config but a
/// DIFFERENT TFM/fidelity environment used to compute the SAME key and could serve one environment's
/// stale output for the other. This pins the fix: a file that is multi-TFM OR floor-engaged is
/// fingerprint-relevant, so the accurate environment's STRIPPED <c>!</c> is never served for the
/// floor environment that KEEPS it.
/// </summary>
/// <remarks>
/// <para>
/// The DEFAULT config ships the CrossFile rule <c>unused_private_member</c> ON, which by itself
/// makes <c>HasCrossFileRules</c> true and folds the fingerprint for every workspace-mode file — so
/// this test DISABLES it via an <c>.editorconfig</c> (<c>csf_rule_unused_private_member = false</c>),
/// isolating the multi-TFM gate as the ONLY thing that can fold the fingerprint. That is the exact
/// configuration in which Finding 1's hazard is reachable.
/// </para>
/// <para>
/// Publishes the process-global <see cref="SemanticModelProvider"/> active workspace, so it runs
/// serialised under the assembly's <c>ActiveWorkspace</c> collection (mirrors
/// <see cref="FormatRunnerGeneratedCacheTests"/>). The published compilations are nullable-ENABLED
/// (the production BCL fallback is nullable-disabled) so the reference-type strip-diff is live —
/// exactly the per-project nullable-aware model the rule runs under in real workspace mode.
/// </para>
/// </remarks>
[Collection("ActiveWorkspace")]
public sealed class FormatRunnerMultiTfmRemovalSafetyCacheTests
    : IDisposable
{
    // A reference-type `!` that is REDUNDANT under any nullable-aware compilation: `s` is
    // flow-proven non-null where it is dereferenced, so stripping the `!` adds no nullable warning.
    // Under accurate references both TFM models agree it is redundant (it strips); under the
    // host-fallback floor the rewriter keeps it (csf cannot prove redundancy on lying annotations).
    private const string SourceWithForgiving
        = "class C { int M() { string s = \"x\"; return s!.Length; } }\n";

    public FormatRunnerMultiTfmRemovalSafetyCacheTests()
        => ClearWorkspace();

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        ClearWorkspace();
    }

    [Fact]
    public async Task The_Accurate_Environments_Stripped_Output_Is_Not_Served_For_The_Floor_Environment()
    {
        var repo
            = NewRepoDir();

        try
        {
            // Disable the default-on CrossFile rule so HasCrossFileRules is FALSE — the multi-TFM
            // gate is then the only path that folds the fingerprint, the exact case Finding 1 fixes.
            WriteCrossFileRuleDisablingEditorConfig(
                repo);

            var file
                = Path
                    .Combine(
                        repo,
                        "C.cs");

            File
                .WriteAllText(
                    file,
                    SourceWithForgiving);

            FormatCache formatCache
                = new();

            var csfConfigResolver
                = CsfConfigResolver
                    .ForScope(
                        [
                            file
                        ]);

            // Environment A — multi-TFM, ACCURATE references. Both TFM models agree the `!` is
            // redundant, so the real pipeline STRIPS it and caches the stripped output under env-A's
            // fingerprint key (multi-TFM makes the file fingerprint-relevant).
            PublishEnvironment(
                file,
                referencesAreApproximate: false);

            await FormatAsync(
                csfConfigResolver,
                file,
                formatCache);

            Assert
                .DoesNotContain(
                    "s!",
                    File
                        .ReadAllText(
                            file));

            // Reset the file to the original bytes (with the `!`) — env B sees the SAME input env A
            // saw, the precondition for a cache-key collision.
            File
                .WriteAllText(
                    file,
                    SourceWithForgiving);

            // Environment B — the SAME two TFM compilations, but one resolved to APPROXIMATE
            // host-fallback references, so the floor engages and the rule must KEEP the `!`. Before
            // the fix env A and env B computed the same IntraFile key (no fingerprint folded for an
            // IntraFile-only run), so env B served env A's stripped output and the `!` was wrongly
            // removed (RED). After the fix the file is fingerprint-relevant and the fingerprint
            // distinguishes the environments, so env B misses env A's entry, runs the pipeline, and
            // keeps the `!` (GREEN).
            PublishEnvironment(
                file,
                referencesAreApproximate: true);

            await FormatAsync(
                csfConfigResolver,
                file,
                formatCache);

            Assert
                .Contains(
                    "s!",
                    File
                        .ReadAllText(
                            file));
        }
        finally
        {
            ClearWorkspace();

            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    // A repo-root temp dir with a .git marker so FormatCache is live (it writes .csf-cache at the
    // repo root and is INERT outside a repo — without this the hit/miss probe is vacuous).
    private static string NewRepoDir()
    {
        var dir
            = Path
                .Combine(
                    Path.GetTempPath(),
                    "csf-multitfm-cache-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        dir,
                        ".git"));

        return dir;
    }

    private static void WriteCrossFileRuleDisablingEditorConfig(
        string repo)
        => File
            .WriteAllText(
                Path
                    .Combine(
                        repo,
                        ".editorconfig"),
                "root = true\n[*.cs]\ncsf_rule_unused_private_member = false\n");

    // Publishes a two-TFM workspace whose newer + older compilations BOTH parse `file` (so the file
    // is multi-TFM and AllModelsForTree carries an extra model), with the OLDER TFM's reference
    // fidelity set by referencesAreApproximate. The two environments publish DISTINCT fingerprints —
    // exactly what production's WorkspaceModel.AllFileEntries yields for an accurate-vs-host-fallback
    // environment (its per-project SHAPE entries encode each TFM's ReferencesAreApproximate flag;
    // that discrimination is pinned directly on AllFileEntries in
    // Csf.Workspace.Tests.Loading.WorkspaceModelAllFileEntriesTests). Published synchronously so the
    // write lands in the test's own AsyncLocal context and the subsequent FormatRunner reads it.
    private static void PublishEnvironment(
        string file,
        bool referencesAreApproximate)
        => SemanticModelProvider
            .SetActiveWorkspace(
                WorkspaceModelFor(
                    file,
                    referencesAreApproximate),
                referencesAreApproximate
                    ? "fingerprint-floor-environment"
                    : "fingerprint-accurate-environment");

    private static WorkspaceModel WorkspaceModelFor(
        string file,
        bool referencesAreApproximate)
        => new(
            Compilations: [
                ProjectCompilationFor(
                    file,
                    "net9.0",
                    referencesAreApproximate: false),
                ProjectCompilationFor(
                    file,
                    "netstandard2.0",
                    referencesAreApproximate),
            ],
            FormattingScope: [
                file
            ],
            Universe: [
                file
            ]);

    // One nullable-ENABLED (project, TFM) compilation that parses `file` under the given moniker +
    // reference fidelity. The two TFMs differ ONLY in their ReferencesAreApproximate flag — modelling
    // a multi-target whose netstandard2.0 facade csf could not resolve and fell back on net11's
    // annotated TPA for. The bound tree carries the real file path so the workspace lookups (keyed on
    // FilePath) match the tree FormatRunner parses.
    private static ProjectCompilation ProjectCompilationFor(
        string file,
        string moniker,
        bool referencesAreApproximate)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    SourceWithForgiving,
                    path: file);

        var cSharpCompilation
            = FileSetCompilation
                .Create(
                    NullableContextOptions.Enable,
                    [
                        syntaxTree
                    ]);

        return new ProjectCompilation(
            cSharpCompilation,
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
                        "P.csproj"),
                ProjectReferences: [],
                TargetFrameworks: [
                    new TargetFramework(
                        moniker)
                ]),
            new TargetFramework(
                moniker))
        {
            ReferencesAreApproximate = referencesAreApproximate,
        };
    }

    private static async Task FormatAsync(
        CsfConfigResolver csfConfigResolver,
        string file,
        FormatCache formatCache)
        => await new FormatRunner(
            cache: formatCache,
            resolver: csfConfigResolver)
            .FormatAsync(
                checkOnly: false,
                path: file,
                useWorkspace: true);

    private static void ClearWorkspace()
        => SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
}
