using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The #150 payoff and the #181 CrossFile integration test for csf's first
/// <c>RuleScope.CrossFile</c> rule, <c>unused_private_member</c>. With the rule ENABLED
/// (<c>csf_rule_unused_private_member = true</c>) and the workspace published fully sound,
/// the whole <see cref="FormatRunner"/> pipeline must:
/// <list type="bullet">
/// <item>KEEP a private field used only by an SDK-pre-emitted GENERATED partial (#150) — and,
/// to prove the test is non-vacuous and the rule is live, REMOVE the same field when no
/// generated partial uses it.</item>
/// <item>KEEP a private field used only by a hand-written SIBLING partial.</item>
/// <item>NOT remove on a DEGRADED workspace (the soundness floor).</item>
/// <item>Have file C's FormatCache entry BUST when the cross-file user changes (#181) — the
/// next run then removes the now-truly-unused field.</item>
/// </list>
/// </summary>
/// <remarks>
/// Mirrors <see cref="GeneratedPartialSafetyTests"/> / <see cref="FormatRunnerGeneratedCacheTests"/>:
/// a restored project (non-stale obj/project.assets.json + .git marker for the cache), the
/// generated file at the real SDK layout, the real <see cref="ProjectLoader"/>, and the
/// load → publish-in-this-context → FormatRunner thread (the AsyncLocal workspace write does
/// not flow out of the awaited loader, so publishing is synchronous here). An <c>.editorconfig</c>
/// with <c>csf_rule_unused_private_member = true</c> turns the default-off rule on, consumed
/// via a <see cref="CsfConfigResolver"/> handed to the runner.
/// </remarks>
[Collection("ActiveWorkspace")]
public sealed class UnusedPrivateMemberCrossFileTests
{
    // The generated partial CALLS the private method Helper across the partial boundary — a use
    // visible only over the whole compilation (#150), so the live rule keeps Helper.
    private const string GeneratedPartialCallingHelper
        = "namespace N; public partial class C { public void G(){ Helper(); } }";

    private const string GeneratedPartialUsingSeed
        = "namespace N; public partial class C { public int Read() => _seed; }";

    // Declares a private method Helper with no in-file caller. Whether Helper survives depends
    // entirely on a cross-file (sibling/generated) caller — the Slice 3 method-reachability path.
    private const string HandWrittenWithHelper
        = """namespace N; public partial class C { private void Helper(){} public int Pub() => 0; }""";

    // _seed is UNINITIALIZED (no `= 1`): with no reader it is never read NOR written -> CS0169
    // (the Slice 1 path). An initialized `= 1` would instead be CS0414 (assigned-but-unread,
    // Slice 2), which this slice does not remove — so the field must be bare here.
    private const string HandWrittenWithSeed
        = """namespace N; public partial class C { private int _seed; public int Pub() => 0; }""";

    [Fact]
    public async Task A_Dead_Method_And_The_Private_Field_It_Read_Only_Are_Both_Removed_In_One_Run()
    {
        // EDGE A through the FULL pipeline: a dead private method reads a private field read ONLY by
        // it, both in the SAME file. The rewriter's fixed-point loop must remove BOTH in one run, so
        // a single `csf` invocation converges and a second run is a byte-identical no-op (--check
        // stable). Pins same-file cascade convergence end-to-end, not just at the unit level.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-cascade-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: """namespace N; public class C { private int _x; private int Helper(){ return _x; } public int Pub() => 0; }""");

            var firstRun
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            // Both the dead method AND its read-only-by-it field vanish in the SAME run.
            Assert
                .DoesNotContain(
                    "Helper",
                    firstRun);

            Assert
                .DoesNotContain(
                    "_x",
                    firstRun);

            // Persist the one-run output, then re-load + re-format: the second run is byte-identical
            // (nothing left to remove) — the same-file cascade reached a fixed point in run one.
            File
                .WriteAllText(
                    handWrittenPath,
                    firstRun);

            Assert
                .Equal(
                    firstRun,
                    await FormatViaFullPipelineAsync(
                        handWrittenPath));
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Dead_Method_In_A_Partial_With_No_Cross_File_User_Is_Removed()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-method-remove-");

        try
        {
            // The CONVERSE of the keep tests: a sibling partial exists but does NOT call Helper, so
            // Helper is unreachable across the whole compilation and the live rule removes it from
            // the declaring file. Proves the keep tests are non-vacuous and method removal runs
            // end-to-end across the partial boundary.
            WriteRestoredProject(
                directoryInfo.FullName);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithHelper);

            WriteFile(
                name: "C.Other.cs",
                projectDirectory: directoryInfo.FullName,
                source: "namespace N; public partial class C { public int Other() => 0; }");

            Assert
                .DoesNotContain(
                    "Helper",
                    await FormatViaFullPipelineAsync(
                        handWrittenPath));
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Degraded_Workspace_Does_Not_Remove_The_Field()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-degraded-");

        try
        {
            // A dangling ProjectReference Degrades the project — IsFullySound is false, so the
            // rule's soundness floor vetoes removal even though _seed has no visible use here
            // (no generated partial, no sibling). The Degraded picture could be hiding the use.
            WriteRestoredProject(
                directoryInfo.FullName,
                danglingProjectReference: true);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithSeed);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .False(
                    loadResult.Model!.IsFullySound);

            var formattedText
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            Assert
                .Contains(
                    "_seed",
                    formattedText);
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Degraded_Workspace_Does_Not_Remove_The_Method()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-method-degraded-");

        try
        {
            // A dangling ProjectReference Degrades the project — IsFullySound is false, so the
            // rule's soundness floor vetoes removal even though Helper has no visible caller (the
            // Degraded picture could be hiding a use in the unloaded project).
            WriteRestoredProject(
                directoryInfo.FullName,
                danglingProjectReference: true);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithHelper);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .False(
                    loadResult.Model!.IsFullySound);

            Assert
                .Contains(
                    "Helper",
                    await FormatViaFullPipelineAsync(
                        handWrittenPath));
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Field_Used_Only_By_A_Generated_Partial_Is_Kept()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-gen-keep-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: GeneratedPartialUsingSeed);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithSeed);

            var formattedText
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            // The #150 payoff: CS0169 is computed over the whole compilation INCLUDING the
            // generated tree, so _seed is seen as used and KEPT — an actual removal-vs-keep
            // decision now that the rule is live, not just symbol resolution.
            Assert
                .Contains(
                    "_seed",
                    formattedText);
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Field_Used_Only_By_A_Hand_Written_Sibling_Partial_Is_Kept()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-sibling-keep-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithSeed);

            // A hand-written SIBLING partial in another file uses _seed — also whole-compilation
            // visible, so no CS0169 and the field is kept.
            WriteFile(
                name: "C.Other.cs",
                projectDirectory: directoryInfo.FullName,
                source: "namespace N; public partial class C { public int Read() => _seed; }");

            var formattedText
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            Assert
                .Contains(
                    "_seed",
                    formattedText);
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Field_With_No_Cross_File_User_Is_Removed()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-gen-remove-");

        try
        {
            // The CONVERSE of the keep test: NO generated partial, no sibling — _seed is truly
            // unused (CS0169 fires) and the live rule REMOVES it. Proves the keep test is
            // non-vacuous and the rule actually runs end-to-end.
            WriteRestoredProject(
                directoryInfo.FullName);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithSeed);

            var formattedText
                = await FormatViaFullPipelineAsync(
                    handWrittenPath);

            Assert
                .DoesNotContain(
                    "_seed",
                    formattedText);
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Method_Used_Only_By_A_Generated_Partial_Is_Kept()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-method-gen-keep-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: GeneratedPartialCallingHelper);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithHelper);

            // The #150 payoff for methods: the only caller is in the generated tree, seen by the
            // whole-compilation reachability, so Helper is anchored live and KEPT.
            Assert
                .Contains(
                    "Helper",
                    await FormatViaFullPipelineAsync(
                        handWrittenPath));
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    [Fact]
    public async Task A_Method_Used_Only_By_A_Hand_Written_Sibling_Partial_Is_Kept()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-method-sibling-keep-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithHelper);

            // A hand-written sibling partial in another file calls Helper — whole-compilation
            // visible, so Helper is live and kept.
            WriteFile(
                name: "C.Other.cs",
                projectDirectory: directoryInfo.FullName,
                source: GeneratedPartialCallingHelper);

            Assert
                .Contains(
                    "Helper",
                    await FormatViaFullPipelineAsync(
                        handWrittenPath));
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    // Loads the workspace via the real pre-pass, publishes it sound IN THIS context, and runs the
    // full FormatRunner with the rule enabled (resolver picks up the .editorconfig), capturing the
    // formatted text instead of writing it.
    private static async Task<string> FormatViaFullPipelineAsync(
        string handWrittenPath)
    {
        Publish(
            await LoadWorkspaceAsync(
                handWrittenPath));

        var formatResult
            = await RunnerFor(
                cache: null,
                handWrittenPath: handWrittenPath)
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

    [Fact]
    public async Task Editing_The_Cross_File_User_Busts_File_Cs_Cache_And_Removes_The_Field()
    {
        // #181: file C's output depends on a sibling tree, so the workspace fingerprint is folded
        // into C's cache key. Editing the generated partial (drop its use of _seed) changes the
        // fingerprint -> C's cached entry is a MISS -> re-format -> _seed, now truly unused, is
        // removed. Proves the CrossFile cache fold busts the dependent file when its cross-file
        // user changes.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-upm-cachebust-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: GeneratedPartialUsingSeed);

            var handWrittenPath
                = WriteFile(
                    name: "C.cs",
                    projectDirectory: directoryInfo.FullName,
                    source: HandWrittenWithSeed);

            FormatCache formatCache
                = new();

            // First run: the generated partial uses _seed, so the rule keeps it. The kept output
            // is cached under the CURRENT workspace fingerprint.
            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            await FormatWithCacheAsync(
                formatCache,
                handWrittenPath);

            Assert
                .Contains(
                    "_seed",
                    File
                        .ReadAllText(
                            handWrittenPath));

            // Edit the cross-file user: the generated partial no longer references _seed.
            File
                .WriteAllText(
                    GeneratedFilePath(
                        directoryInfo.FullName),
                    "namespace N; public partial class C { public int Read() => 0; }");

            // Re-load + re-publish: the new fingerprint differs, so C's cached (kept) entry is a
            // MISS. The file re-formats; _seed is now CS0169 and is removed.
            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            await FormatWithCacheAsync(
                formatCache,
                handWrittenPath);

            Assert
                .DoesNotContain(
                    "_seed",
                    File
                        .ReadAllText(
                            handWrittenPath));
        }
        finally
        {
            ClearWorkspace(
                directoryInfo);
        }
    }

    // Mirrors FormatRunnerGeneratedCacheTests.WriteRestoredProject, plus an .editorconfig that
    // turns the default-off rule ON. <paramref name="danglingProjectReference"/> Degrades the
    // project (the reference resolves to nothing) so IsFullySound is false.
    private static void WriteRestoredProject(
        string projectDirectory,
        bool danglingProjectReference = false)
    {
        var projectPath
            = Path
                .Combine(
                    projectDirectory,
                    "App.csproj");

        var projectReferenceItem
            = danglingProjectReference
                ? """<ItemGroup><ProjectReference Include="..\Missing\Missing.csproj" /></ItemGroup>"""
                : "";

        File
            .WriteAllText(
                projectPath,
                $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net9.0</TargetFramework>
                <Nullable>enable</Nullable>
              </PropertyGroup>
              {projectReferenceItem}
            </Project>
            """);

        File
            .WriteAllText(
                Path
                    .Combine(
                        projectDirectory,
                        ".editorconfig"),
                "root = true\n[*.cs]\ncsf_rule_unused_private_member = true\n");

        // .git marker so FormatCache is live (it writes .csf-cache at the repo root and is inert
        // outside a repo — without this the hit/miss probe would be vacuous).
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

    // The obj path the generated partial lives at (the real SDK EmitCompilerGeneratedFiles layout).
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

    private static string WriteFile(
        string name,
        string projectDirectory,
        string source)
    {
        var filePath
            = Path
                .Combine(
                    projectDirectory,
                    name);

        File
            .WriteAllText(
                filePath,
                source);

        return filePath;
    }

    // Publishes the loaded workspace (model + fingerprint + has-generated-trees + IS-FULLY-SOUND)
    // the way Program.cs does post-await. The soundness flag is what authorises the rule to remove.
    private static void Publish(
        ParameterReorderPrePass.PrePassResult prePassResult)
        => SemanticModelProvider
            .SetActiveWorkspace(
                hasGeneratedTrees: prePassResult
                    .WorkspaceModel
                    ?.HasGeneratedTrees
                    ?? false,
                isFullySound: prePassResult
                    .WorkspaceModel
                    ?.IsFullySound
                    ?? false,
                workspace: prePassResult.WorkspaceModel,
                workspaceFingerprint: prePassResult.WorkspaceFingerprint);

    private static async Task<ParameterReorderPrePass.PrePassResult> LoadWorkspaceAsync(
        string handWrittenPath)
        => await ParameterReorderPrePass
            .RunAsync(
                [
                    handWrittenPath
                ],
                memberReorderEnabled: true,
                parameterReorderEnabled: true);

    // Runs the cached path (writes to disk) the way the CLI does — same resolver-enabled runner,
    // sharing the supplied cache across calls so the hit/miss is real.
    private static async Task FormatWithCacheAsync(
        FormatCache formatCache,
        string handWrittenPath)
        => await RunnerFor(
            cache: formatCache,
            handWrittenPath: handWrittenPath)
            .FormatAsync(
                checkOnly: false,
                path: handWrittenPath,
                useWorkspace: true);

    // A FormatRunner whose resolver enables unused_private_member for this scope (the .editorconfig
    // written by WriteRestoredProject sets csf_rule_unused_private_member = true).
    private static FormatRunner RunnerFor(
        FormatCache? cache,
        string handWrittenPath)
        => new(
            cache: cache,
            resolver: CsfConfigResolver
                .ForScope(
                    [
                        handWrittenPath
                    ]));

    private static void ClearWorkspace(
        DirectoryInfo directoryInfo)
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
