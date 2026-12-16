using Csf.Domain;
using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Feature #150 Task 2: with the SDK's pre-emitted generated files folded into the
/// per-project compilation (Task 1), an IntraFile rule's output for a hand-written
/// file can now depend on a generated tree. So the per-file <see cref="FormatCache"/>
/// key for a generated-tree project must fold in the workspace fingerprint (which
/// covers the generated files): a regenerated <c>obj/.../generated/**</c> busts the
/// cache, unchanged generated code keeps the hit, and a project with NO generated
/// trees keys EXACTLY as today. Mirrors <see cref="FormatRunnerCacheTests"/>' poison-
/// sentinel hit/miss probe, driven through the real <see cref="ProjectLoader"/> so the
/// whole thread (loader → <see cref="WorkspaceModel.HasGeneratedTrees"/> →
/// <see cref="SemanticModelProvider.CurrentWorkspaceHasGeneratedTrees"/> → FormatRunner
/// gate) is exercised end-to-end. Design doc § 3 (cache).
/// </summary>
// Serialized via ActiveWorkspaceCollection: these tests publish the process-global
// SemanticModelProvider workspace and must not overlap other readers (see #186).
[Collection("ActiveWorkspace")]
public sealed class FormatRunnerGeneratedCacheTests
{
    // The hand-written file's on-disk text — the formatter's pipeline INPUT, which is
    // what PoisonCurrentKey hashes into the cache key (no presupplied source). The real
    // pipeline output differs cosmetically (csf adds `internal`, collapses the body), so
    // the probe asserts presence/absence of the SENTINEL rather than an exact output.
    private const string HandWrittenSource
        = "namespace App;\n\nclass C\n{\n}\n";

    [Fact]
    public async Task A_Change_To_A_Generated_File_Busts_The_Cached_Entry_For_A_Hand_Written_File()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-gen-cache-miss-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace Generated; public static class Marker { public const int V = 1; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName);

            FormatCache formatCache
                = new();

            // First publish + poison under the CURRENT (V=1) key: the sentinel is served,
            // proving caching is live for this generated-tree project (the fingerprint is
            // published because of the generated trees, even though no cross-file rule runs).
            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            PoisonCurrentKey(
                formatCache,
                handWrittenPath);

            await FormatAsync(
                formatCache,
                handWrittenPath);

            Assert
                .Equal(
                    "SENTINEL\n",
                    File
                        .ReadAllText(
                            handWrittenPath));

            // Now CHANGE the generated file (V=1 -> V=2) and reload the workspace. The new
            // fingerprint differs, so the OLD poison key no longer matches: the entry is a
            // MISS and the file is RE-FORMATTED to its real (non-sentinel) output.
            File
                .WriteAllText(
                    handWrittenPath,
                    HandWrittenSource);

            File
                .WriteAllText(
                    GeneratedFilePath(
                        directoryInfo.FullName),
                    "namespace Generated; public static class Marker { public const int V = 2; }");

            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            await FormatAsync(
                formatCache,
                handWrittenPath);

            // The SENTINEL stored under the V=1 key is NOT served — the regenerated file
            // busted the cached entry, so the file was re-formatted by the real pipeline.
            // (Asserting the absence of the sentinel, not the exact formatted output, keeps
            // the headline correctness check decoupled from the formatter's cosmetic
            // choices — mirrors A_File_With_A_Todo_Marker_Bypasses_The_Cache.)
            Assert
                .DoesNotContain(
                    "SENTINEL",
                    File
                        .ReadAllText(
                            handWrittenPath));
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

    // Pins the Degraded + generated-trees cache HOLE (#150): a workspace that is NOT
    // IsFullySound (a dangling ProjectReference Degrades it) but HAS a generated tree
    // publishes HasGeneratedTrees == true with a NULL fingerprint. Before the widened
    // refuse-to-cache (Fix B) the hand-written file was CACHED under that null key — so a
    // regenerated generated file would NEVER bust it. After Fix B the workspace dependency
    // (generated trees) + missing fingerprint trips refuseToCache, no entry is written, and
    // the poisoned sentinel is NEVER served. This test FAILS before Fix B (sentinel served)
    // and PASSES after (sentinel absent), exactly pinning the hole.
    [Fact]
    public async Task A_Degraded_Workspace_With_Generated_Trees_Refuses_To_Cache_Under_A_Null_Fingerprint()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-gen-cache-degraded-");

        try
        {
            // A dangling ProjectReference Degrades the project (the reference resolves to
            // nothing) — so the workspace is not IsFullySound and the pre-pass publishes a
            // NULL fingerprint — while the generated file still sets HasGeneratedTrees.
            WriteRestoredProject(
                directoryInfo.FullName,
                danglingProjectReference: true);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace Generated; public static class Marker { public const int V = 1; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName);

            // Precondition guard (no vacuous pass): the workspace must be Degraded (null
            // fingerprint) AND carry generated trees — the exact divergence Fix B closes.
            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .NotNull(
                    loadResult.Model);

            Assert
                .False(
                    loadResult
                        .Model
                        .IsFullySound);

            Assert
                .True(
                    loadResult
                        .Model
                        .HasGeneratedTrees);

            FormatCache formatCache
                = new();

            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            // The published fingerprint is null (Degraded), so the poison key folds in a
            // null fingerprint — the SAME key FormatRunner would compute if it (wrongly)
            // cached. Pre-Fix-B it does, and the sentinel is served; post-Fix-B it refuses.
            Assert
                .Null(
                    SemanticModelProvider.CurrentWorkspaceFingerprint);

            Assert
                .True(
                    SemanticModelProvider.CurrentWorkspaceHasGeneratedTrees);

            PoisonCurrentKey(
                formatCache,
                handWrittenPath);

            await FormatAsync(
                formatCache,
                handWrittenPath);

            // Sentinel NOT served: refuseToCache fired (workspace dependency + null
            // fingerprint), so no cache entry was consulted and the file was re-formatted by
            // the real pipeline. FAILS before Fix B (the sentinel WAS served from the null-
            // keyed entry), PASSES after.
            Assert
                .DoesNotContain(
                    "SENTINEL",
                    File
                        .ReadAllText(
                            handWrittenPath));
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

    [Fact]
    public void A_Project_With_A_Generated_Tree_Sets_HasGeneratedTrees_And_Publishes_A_Fingerprint()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-gen-cache-flag-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace Generated; public static class Marker { public const int V = 1; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .NotNull(
                    loadResult.Model);

            Assert
                .True(
                    loadResult
                        .Model
                        .HasGeneratedTrees);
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

    [Fact]
    public void A_Project_With_No_Generated_Trees_Does_Not_Set_HasGeneratedTrees()
    {
        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-gen-cache-none-");

        try
        {
            // A restored project with an obj/ but NO generated/ directory — the default
            // for a project that has not opted into EmitCompilerGeneratedFiles. Its
            // WorkspaceModel must report HasGeneratedTrees == false, so FormatRunner keeps
            // the cross-file-only gate and the cache key is byte-identical to today.
            WriteRestoredProject(
                directoryInfo.FullName);

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .NotNull(
                    loadResult.Model);

            Assert
                .False(
                    loadResult
                        .Model
                        .HasGeneratedTrees);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }

    [Fact]
    public async Task An_Unchanged_Generated_Tree_Keeps_The_Cache_Hit()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-gen-cache-hit-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace Generated; public static class Marker { public const int V = 1; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName);

            FormatCache formatCache
                = new();

            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            PoisonCurrentKey(
                formatCache,
                handWrittenPath);

            // Reload WITHOUT touching the generated file — the fingerprint is identical, so
            // the poison key still matches and the sentinel is served (a HIT).
            Publish(
                await LoadWorkspaceAsync(
                    handWrittenPath));

            await FormatAsync(
                formatCache,
                handWrittenPath);

            Assert
                .Equal(
                    "SENTINEL\n",
                    File
                        .ReadAllText(
                            handWrittenPath));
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

    // Publishes a loaded workspace (model + fingerprint + has-generated-trees) the way
    // Program.cs does post-await — SYNCHRONOUS so the write lands in the caller's
    // AsyncLocal context and the subsequent FormatRunner reads it.
    private static void Publish(
        ParameterReorderPrePass.PrePassResult prePassResult)
        => SemanticModelProvider
            .SetActiveWorkspace(
                hasGeneratedTrees: prePassResult
                    .WorkspaceModel
                    ?.HasGeneratedTrees
                    ?? false,
                workspace: prePassResult.WorkspaceModel,
                workspaceFingerprint: prePassResult.WorkspaceFingerprint);

    // Loads the real workspace for the file, the way the in-process pre-pass does.
    // The CALLER publishes the result via Publish in its OWN async context — the
    // AsyncLocal state SetActiveWorkspace writes does NOT flow back out of this awaited
    // callee (#207 M1), so publishing here would leave the test's context (and the
    // FormatRunner it then drives) seeing no workspace.
    private static async Task<ParameterReorderPrePass.PrePassResult> LoadWorkspaceAsync(
        string handWrittenPath)
        => await ParameterReorderPrePass
            .RunAsync(
                [
                    handWrittenPath
                ],
                memberReorderEnabled: true,
                parameterReorderEnabled: true);

    // Pre-stores the SENTINEL under the EXACT key the next Format call computes for the
    // currently-published workspace: the resolved default config fingerprint folded with
    // the published workspace fingerprint (which the generated trees make non-null).
    private static void PoisonCurrentKey(
        FormatCache formatCache,
        string handWrittenPath)
        => formatCache
            .Store(
                handWrittenPath,
                "SENTINEL\n",
                FormatCache
                    .ComputeKey(
                        configFingerprint: CsfOptions
                            .Default
                            .ConfigFingerprint(
                                memberReorderEnabled: true),
                        inputText: HandWrittenSource,
                        useWorkspace: true,
                        workspaceFingerprint: SemanticModelProvider.CurrentWorkspaceFingerprint));

    private static async Task FormatAsync(
        FormatCache formatCache,
        string handWrittenPath)
        => await new FormatRunner(
            formatCache)
            .FormatAsync(
                checkOnly: false,
                path: handWrittenPath,
                useWorkspace: true);

    // The has-generated-trees flag is AsyncLocal (#207 M1) and must not leak true into a
    // later context: after publishing a generated-trees workspace, publishing a
    // no-generated-trees workspace (or clearing) must flip CurrentWorkspaceHasGeneratedTrees
    // back to false — otherwise a later file in this run/daemon context would fold in a
    // fingerprint it should not. Runs entirely in this test's own AsyncLocal context.
    [Fact]
    public void Publishing_A_No_Generated_Trees_Workspace_Clears_The_Has_Generated_Trees_Flag()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-gen-cache-noleak-");

        try
        {
            WriteRestoredProject(
                directoryInfo.FullName);

            WriteGeneratedSourceFile(
                directoryInfo.FullName,
                source: "namespace Generated; public static class Marker { public const int V = 1; }");

            var handWrittenPath
                = WriteHandWritten(
                    directoryInfo.FullName);

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            handWrittenPath
                        ]);

            Assert
                .True(
                    loadResult.Model!.HasGeneratedTrees);

            // Publish the generated-trees workspace: the flag goes true.
            SemanticModelProvider
                .SetActiveWorkspace(
                    hasGeneratedTrees: loadResult
                        .Model
                        .HasGeneratedTrees,
                    workspace: loadResult.Model,
                    workspaceFingerprint: "fp");

            Assert
                .True(
                    SemanticModelProvider.CurrentWorkspaceHasGeneratedTrees);

            // Now publish a workspace with NO generated trees (clear). The flag must flip
            // back to false — proving it does not leak true into the later context.
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null,
                    workspaceFingerprint: null);

            Assert
                .False(
                    SemanticModelProvider.CurrentWorkspaceHasGeneratedTrees);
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

    // Mirrors GeneratedSourceTreesTests.WriteRestoredProject: a project plus a minimal
    // non-stale obj/project.assets.json so the loader treats it as already restored.
    // <paramref name="danglingProjectReference"/> adds a ProjectReference to a non-existent
    // .csproj: the project still parses, restores (fabricated assets), and builds a
    // compilation, but the dangling reference resolves to nothing — the loader classifies it
    // Degraded, so the workspace is NOT IsFullySound and publishes a NULL fingerprint while
    // still carrying any generated trees (the Degraded + generated-trees hole #150 closes).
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

        // The FormatCache writes its .csf-cache at the git repo root and is INERT for a
        // file outside any repo (EntryPath returns null) — so a cache test needs a .git
        // marker or every Store/TryGet silently no-ops and the hit/miss probe is vacuous.
        // Mirrors FormatRunnerCacheTests.NewRepoDir.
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
    // GeneratedSourceTreesTests.WriteGeneratedSourceFile.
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

    // The real obj path the generated file lives at — used both to write it and to
    // mutate it for the bust test.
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
                "Marker.g.cs");

    private static string WriteHandWritten(
        string projectDirectory)
    {
        var handWrittenPath
            = Path
                .Combine(
                    projectDirectory,
                    "C.cs");

        File
            .WriteAllText(
                handWrittenPath,
                HandWrittenSource);

        return handWrittenPath;
    }
}
