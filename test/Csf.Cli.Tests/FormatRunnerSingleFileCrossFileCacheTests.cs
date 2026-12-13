using Csf.Io;
using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// FIX 2 (EDGE B): in SINGLE-FILE / no-workspace mode (<c>useWorkspace == false</c>) a
/// <c>RuleScope.CrossFile</c> rule cannot run — it needs a fully-sound workspace — and there is
/// no cross-file dependency, so folding the (absent) workspace fingerprint into the cache key and
/// firing the refuse-to-cache advisory are both spurious. <see cref="FormatRunner"/> must
/// therefore treat a CrossFile / generated dependency as cache-relevant ONLY when
/// <c>useWorkspace</c> is true: single-file runs cache normally and print no advisory, while the
/// genuine workspace-mode-but-null-fingerprint case still refuses + advises.
/// </summary>
/// <remarks>
/// These tests mutate <see cref="FormatRunner.RefuseToCacheAdvisorySink"/> + the process-scope
/// dedup flag (and, for the workspace-mode guard, the global
/// <see cref="SemanticModelProvider"/> active workspace), so they run serialised under the
/// assembly's <c>ActiveWorkspace</c> collection — mirroring
/// <see cref="FormatRunnerRefuseToCacheAdvisoryTests"/> / <see cref="FormatRunnerGeneratedCacheTests"/>.
/// The cross-file rule is turned on via an <c>.editorconfig</c> (<c>csf_rule_unused_private_member
/// = true</c>) consumed through a <see cref="CsfConfigResolver"/>, so
/// <c>SemanticRewriterPipeline.HasCrossFileRules</c> is genuinely true for the run.
/// </remarks>
[Collection("ActiveWorkspace")]
public sealed class FormatRunnerSingleFileCrossFileCacheTests
    : IDisposable
{
    private readonly Action<string> _originalSink;

    public FormatRunnerSingleFileCrossFileCacheTests()
    {
        _originalSink
            = FormatRunner.RefuseToCacheAdvisorySink;

        FormatRunner.ResetRefuseToCacheAdvisoryStateForTesting();

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
    }

    [Fact]
    public async Task A_Single_File_Run_With_A_Cross_File_Rule_Caches_And_Does_Not_Advise()
    {
        // With the CrossFile rule ENABLED but no workspace (useWorkspace: false), caching is safe
        // (no cross-file rule can run) so the poisoned sentinel IS served, and no advisory prints.
        // FAILS before FIX 2 (refuseToCache fired on the null fingerprint -> no cache hit, and the
        // advisory printed); PASSES after.
        List<string> capturedMessages
            = new();

        FormatRunner.RefuseToCacheAdvisorySink
            = capturedMessages
                .Add;

        var repo
            = NewRepoDir();

        try
        {
            WriteRuleEnablingEditorConfig(
                repo);

            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            const string source
                = "class C { }\n";

            File
                .WriteAllText(
                    file,
                    source);

            FormatCache formatCache
                = new();

            var csfConfigResolver
                = CsfConfigResolver
                    .ForScope(
                        [
                            file
                        ]);

            // Poison the EXACT key the single-file run computes: the resolved (rule-enabled)
            // config fingerprint folded with useWorkspace:false and a null workspace fingerprint
            // (single-file mode has none). If FormatRunner caches, the sentinel is served.
            formatCache
                .Store(
                    file,
                    "SENTINEL\n",
                    FormatCache
                        .ComputeKey(
                            configFingerprint: csfConfigResolver
                                .For(
                                    file)
                                .ConfigFingerprint(
                                    memberReorderEnabled: true),
                            inputText: source,
                            useWorkspace: false,
                            workspaceFingerprint: null));

            await new FormatRunner(
                cache: formatCache,
                resolver: csfConfigResolver)
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: false);

            // Cached: the sentinel was served (refuseToCache did NOT fire in single-file mode).
            Assert
                .Equal(
                    "SENTINEL\n",
                    File
                        .ReadAllText(
                            file));

            // Silent: no spurious refuse-to-cache advisory in single-file mode.
            Assert
                .Empty(
                    capturedMessages);
        }
        finally
        {
            Directory
                .Delete(
                    repo,
                    recursive: true);
        }
    }

    [Fact]
    public async Task A_Workspace_Mode_Run_With_A_Null_Fingerprint_Still_Advises()
    {
        // Regression guard: the GENUINE refuse-to-cache case must be preserved. A workspace-mode
        // run (useWorkspace: true) with the CrossFile rule enabled but NO published fingerprint
        // (none set -> null) still refuses to cache AND advises — FIX 2 only narrows single-file
        // mode, never the real workspace-dependency-but-null-fingerprint hole (#184/#150).
        List<string> capturedMessages
            = new();

        FormatRunner.RefuseToCacheAdvisorySink
            = capturedMessages
                .Add;

        var repo
            = NewRepoDir();

        try
        {
            WriteRuleEnablingEditorConfig(
                repo);

            var file
                = Path
                    .Combine(
                        repo,
                        "a.cs");

            File
                .WriteAllText(
                    file,
                    "class C { }\n");

            // No workspace published: CurrentWorkspaceFingerprint is null while a CrossFile rule
            // is enabled -> the workspace-mode run has a real dependency it cannot key, so it must
            // refuse + advise.
            await new FormatRunner(
                cache: new FormatCache(),
                resolver: CsfConfigResolver
                    .ForScope(
                        [
                            file
                        ]))
                .FormatAsync(
                    checkOnly: false,
                    path: file,
                    useWorkspace: true);

            Assert
                .Single(
                    capturedMessages);
        }
        finally
        {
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
                    "csf-single-xfile-cache-" + Guid.NewGuid().ToString("N"));

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        dir,
                        ".git"));

        return dir;
    }

    // Turns the default-off CrossFile rule ON for the scope, so HasCrossFileRules is true and the
    // pre-FIX-2 refuse-to-cache / advisory branch would fire even in single-file mode.
    private static void WriteRuleEnablingEditorConfig(
        string repo)
        => File
            .WriteAllText(
                Path
                    .Combine(
                        repo,
                        ".editorconfig"),
                "root = true\n[*.cs]\ncsf_rule_unused_private_member = true\n");

    public void Dispose()
    {
        GC
            .SuppressFinalize(
                this);

        FormatRunner.RefuseToCacheAdvisorySink
            = _originalSink;

        FormatRunner.ResetRefuseToCacheAdvisoryStateForTesting();

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
    }
}
