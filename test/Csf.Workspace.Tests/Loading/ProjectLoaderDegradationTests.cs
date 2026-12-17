using System.Diagnostics;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderDegradationTests
{
    // On the no-.sln code path, DrainProjectGraph walks the project-reference graph and
    // calls ProjectFile.Parse for each discovered .csproj. A malformed .csproj on that
    // path must NOT collapse the whole run — only that project is skipped; the rest of
    // the workspace still loads. This test would fail (null model or throw) against the
    // unguarded DrainProjectGraph and passes after Fix 1.
    [Fact]
    public void A_Malformed_Csproj_On_The_Graph_Walk_Path_Degrades_That_Project_Not_The_Whole_Run()
    {
        using var degradationFixture
            = DegradationFixture.WithMalformedGraphReference();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .AppFilePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        Assert
            .Contains(
                degradationFixture
                    .AppProjectPath,
                loadResult
                    .Model
                    .Outcomes
                    .Select(
                        outcome => outcome
                            .Project
                            .ProjectFilePath));
    }

    [Fact]
    public void A_Missing_Referenced_Project_Degrades_The_Referrer_But_Loads_The_Rest()
    {
        using var degradationFixture
            = DegradationFixture.WithMissingReference();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .AppFilePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        var projectLoadOutcome
            = loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture
                            .AppProjectPath);

        Assert
            .Equal(
                ProjectSoundness.Degraded,
                projectLoadOutcome
                    .Soundness);
    }

    // A genuine project-reference cycle (A <-> B) must no longer collapse the whole run
    // into one flat parallel level (the interim behaviour, where C could build before its
    // dependencies and falsely Degrade). With SCC-aware ordering the acyclic remainder (C)
    // builds in correct dependency order and stays Sound; ONLY the cycle members (A, B) are
    // Degraded. The .sln enclosing all three makes Load see A/B/C even though C — the file
    // we ask to format — references neither.
    [Fact]
    public void A_Project_Cycle_Degrades_Its_Members_And_Loads_The_Acyclic_Remainder()
    {
        using var degradationFixture
            = DegradationFixture.WithTwoProjectCycle();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .CFilePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        Assert
            .Equal(
                ProjectSoundness.Sound,
                loadResult
                    .Model
                    .Outcomes
                    .Single(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            == degradationFixture
                                .CProjectPath)
                    .Soundness);

        // Every cycle member (A, B) is Degraded — and specifically with the CYCLE detail,
        // not the generic unresolved-reference detail. The detail is what makes this a
        // genuine fail-first against the interim: the interim's flat-level fallback degrades
        // A/B via the ordinary "references did not resolve" path and never attributes the
        // cycle, so this assertion fails until the SCC code forces the cycle classification.
        Assert
            .All(
                loadResult
                    .Model
                    .Outcomes
                    .Where(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            != degradationFixture
                                .CProjectPath),
                outcome =>
                    {
                        Assert
                            .Equal(
                                ProjectSoundness.Degraded,
                                outcome
                                    .Soundness);

                        Assert
                            .Equal(
                                "participates in a project reference cycle",
                                outcome
                                    .Detail);
                    });
    }

    // A project that references its own .csproj is a self-loop: the SCC algorithm
    // classifies it as a non-trivial SCC (singleton with self-loop), and CycleAwareOutcome
    // forces it Degraded with the cycle detail message.
    [Fact]
    public void A_Self_Referencing_Project_Is_Degraded_As_A_Cycle()
    {
        using var degradationFixture
            = DegradationFixture.WithSelfReferencingProject();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .SoloFilePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        var projectLoadOutcome
            = loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture
                            .SoloProjectPath);

        Assert
            .Equal(
                ProjectSoundness.Degraded,
                projectLoadOutcome
                    .Soundness);

        Assert
            .Equal(
                "participates in a project reference cycle",
                projectLoadOutcome
                    .Detail);
    }

    // A cycle (A <-> B) whose members BOTH depend on an acyclic project (Core). The
    // condensation DAG has Core in level 0 (no dependencies) and the A/B SCC in level 1
    // (depends on Core). Core must be Sound; A and B must be Degraded (cycle members).
    [Fact]
    public void An_Acyclic_Project_A_Cycle_Depends_On_Stays_Sound_While_The_Cycle_Is_Degraded()
    {
        using var degradationFixture
            = DegradationFixture.WithCycleDependingOnAcyclicProject();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .CoreFilePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        Assert
            .Equal(
                ProjectSoundness.Sound,
                loadResult
                    .Model
                    .Outcomes
                    .Single(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            == degradationFixture
                                .CoreProjectPath)
                    .Soundness);

        Assert
            .All(
                loadResult
                    .Model
                    .Outcomes
                    .Where(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            != degradationFixture
                                .CoreProjectPath),
                outcome => Assert
                    .Equal(
                        ProjectSoundness.Degraded,
                        outcome
                            .Soundness));
    }

    [Fact]
    public void An_Analyzer_ProjectReference_Does_Not_Degrade_The_Referrer()
    {
        // The referenced analyzer project is even MISSING, yet because the reference is
        // ReferenceOutputAssembly="false" (a build-only/analyzer edge, not a compile reference)
        // the loader skips it and App stays Sound. Without the fix this degraded App exactly like
        // WithMissingReference above.
        using var degradationFixture
            = DegradationFixture.WithAnalyzerReference();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .AppFilePath
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        var projectLoadOutcome
            = loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture
                            .AppProjectPath);

        Assert
            .Equal(
                ProjectSoundness.Sound,
                projectLoadOutcome
                    .Soundness);
    }

    // Lays out and restores a one-project workspace whose only flaw is a ProjectReference
    // to a non-existent .csproj. App itself restores cleanly (no missing packages), so it
    // builds a compilation — but the dangling project reference cannot resolve to anything,
    // which the loader must classify as Degraded rather than aborting the whole run.
    // Restores under /var/tmp (NOT the /tmp tmpfs) and cleans up on Dispose, mirroring the
    // real-restore idiom in ProjectLoaderTests.
    // DegradationFixture is internal so ProjectLoaderSoundWithFailedPeerTests (which lives
    // outside this class in the "ActiveWorkspace" collection) can also reference it.
    internal sealed class DegradationFixture
        : IDisposable
    {
        private readonly DirectoryInfo _rootDirectory;

        private DegradationFixture(
            DirectoryInfo rootDirectory,
            string appFilePath = "",
            string appProjectPath = "",
            string brokenFilePath = "",
            string brokenProjectPath = "",
            string cFilePath = "",
            string cProjectPath = "",
            string coreFilePath = "",
            string coreProjectPath = "",
            string soloFilePath = "",
            string soloProjectPath = "",
            string soundAssemblyName = "",
            string soundFilePath = "",
            string soundProjectPath = "")
        {
            AppFilePath
                = appFilePath;

            AppProjectPath
                = appProjectPath;

            BrokenFilePath
                = brokenFilePath;

            BrokenProjectPath
                = brokenProjectPath;

            CFilePath
                = cFilePath;

            CProjectPath
                = cProjectPath;

            CoreFilePath
                = coreFilePath;

            CoreProjectPath
                = coreProjectPath;

            SoloFilePath
                = soloFilePath;

            SoloProjectPath
                = soloProjectPath;

            SoundAssemblyName
                = soundAssemblyName;

            SoundFilePath
                = soundFilePath;

            SoundProjectPath
                = soundProjectPath;

            _rootDirectory
                = rootDirectory;
        }

        public string AppFilePath { get; }

        public string AppProjectPath { get; }

        public string BrokenFilePath { get; }

        public string BrokenProjectPath { get; }

        public string CFilePath { get; }

        public string CProjectPath { get; }

        public string CoreFilePath { get; }

        public string CoreProjectPath { get; }

        public string SoloFilePath { get; }

        public string SoloProjectPath { get; }

        public string SoundAssemblyName { get; }

        public string SoundFilePath { get; }

        public string SoundProjectPath { get; }

        public void Dispose()
            => _rootDirectory
                .Delete(
                    recursive: true);

        // App.csproj (net9.0) whose ONLY ProjectReference is an analyzer / build-only reference
        // (ReferenceOutputAssembly="false", OutputItemType="Analyzer") to a MISSING project. Such a
        // reference contributes no compile-time types, so the loader must NOT treat it as a compile
        // reference — even though it is unresolvable, App stays SOUND (the real-world shape: an
        // in-repo analyzer that is netstandard2.0 and referenced from net{N} consumers).
        public static DegradationFixture WithAnalyzerReference()
        {
            var rootDirectory
                = CreateVarTmpSubdirectory();

            var appDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                rootDirectory
                                    .FullName,
                                "App"));

            var appProjectPath
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    appProjectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Analyzers\Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" /></ItemGroup>
                </Project>
                """);

            var appFilePath
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    appFilePath,
                    "class Program { static void Main() { } }");

            Restore(
                appDirectory
                    .FullName);

            return new DegradationFixture(
                appFilePath: appFilePath,
                appProjectPath: Path
                    .GetFullPath(
                        appProjectPath),
                rootDirectory: rootDirectory);
        }

        // Lays out a workspace where a genuine A <-> B cycle depends on an acyclic Core:
        //   Core/Core.csproj — no references; well-formed, fabricated assets
        //   A/A.csproj       — references B AND Core; well-formed, fabricated assets
        //   B/B.csproj       — references A AND Core; well-formed, fabricated assets → A <-> B cycle
        //   Cycle.sln        — lists Core, A, B so Load sees all three from Core's file alone
        //
        // The condensation DAG has Core at level 0 and the {A, B} SCC at level 1. Core
        // builds first and stays Sound; A and B (the cycle) are forced Degraded.
        // Assets are fabricated (not restored) — the same idiom as WithTwoProjectCycle.
        public static DegradationFixture WithCycleDependingOnAcyclicProject()
        {
            var directoryInfo
                = CreateVarTmpSubdirectory();

            var coreProjectPath
                = WriteRestoredProject(
                    "Core",
                    directoryInfo);

            var aProjectPath
                = WriteRestoredProject(
                    "A",
                    directoryInfo,
                    "B",
                    "Core");

            var bProjectPath
                = WriteRestoredProject(
                    "B",
                    directoryInfo,
                    "A",
                    "Core");

            WriteSolution(
                directoryInfo,
                aProjectPath,
                bProjectPath,
                coreProjectPath);

            return new DegradationFixture(
                coreFilePath: Path
                    .Combine(
                        Path
                            .GetDirectoryName(
                                coreProjectPath)!,
                        "Core.cs"),
                coreProjectPath: coreProjectPath,
                rootDirectory: directoryInfo);
        }

        // Creates a no-.sln workspace:
        //   App/App.csproj  — well-formed, restored; has a ProjectReference to Broken.csproj
        //   Broken/Broken.csproj — EXISTS but contains truncated/invalid XML
        //
        // Setup order matters:
        //   1. Write App.csproj with the ProjectReference.
        //   2. Restore App with --no-dependencies so dotnet skips the not-yet-present
        //      Broken.csproj and produces project.assets.json for App.
        //   3. Create the malformed Broken.csproj so File.Exists returns true on the
        //      graph walk — exactly the case the DrainProjectGraph guard must handle.
        //
        // Without the guard, DrainProjectGraph calls ProjectFile.Parse(Broken.csproj),
        // which throws XmlException; that propagates to ProjectLoader.Load's outer catch
        // and collapses the whole run to file-only (null model). With the guard, Broken
        // is skipped, App still loads, and the model is non-null.
        public static DegradationFixture WithMalformedGraphReference()
        {
            var rootDirectory
                = CreateVarTmpSubdirectory();

            var appDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                rootDirectory
                                    .FullName,
                                "App"));

            var brokenDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                rootDirectory
                                    .FullName,
                                "Broken"));

            var appProjectPath
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    appProjectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Broken\Broken.csproj" /></ItemGroup>
                </Project>
                """);

            var appFilePath
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    appFilePath,
                    "class Program { static void Main() { } }");

            // Restore App before Broken.csproj exists: dotnet skips the not-yet-present
            // ProjectReference and writes project.assets.json for App. --no-dependencies
            // ensures dotnet restore does not try to parse the (not-yet-present) Broken project.
            RestoreNoDependencies(
                appDirectory
                    .FullName);

            // Create the malformed Broken.csproj AFTER App's restore so File.Exists passes on
            // the graph walk but the restore succeeded. Invalid XML triggers XmlException in
            // ProjectFile.Parse — the exception the guard must catch.
            File
                .WriteAllText(
                    Path
                        .Combine(
                            brokenDirectory
                                .FullName,
                            "Broken.csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><TRUNCATED");

            return new DegradationFixture(
                appFilePath: appFilePath,
                appProjectPath: Path
                    .GetFullPath(
                        appProjectPath),
                rootDirectory: rootDirectory);
        }

        // Restores <paramref name="projectDirectory"/> skipping recursive project-reference
        // parsing. Used when a referenced .csproj is absent or malformed at restore time; the
        // referrer still gets its project.assets.json so the loader can build a compilation.
        private static void RestoreNoDependencies(
            string projectDirectory)
            => RunRestore(
                "restore --no-dependencies",
                projectDirectory);

        public static DegradationFixture WithMissingReference()
        {
            var rootDirectory
                = CreateVarTmpSubdirectory();

            var appDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                rootDirectory
                                    .FullName,
                                "App"));

            var appProjectPath
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "App.csproj");

            File
                .WriteAllText(
                    appProjectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Missing\Missing.csproj" /></ItemGroup>
                </Project>
                """);

            var appFilePath
                = Path
                    .Combine(
                        appDirectory
                            .FullName,
                        "Program.cs");

            File
                .WriteAllText(
                    appFilePath,
                    "class Program { static void Main() { } }");

            // A real restore so App.csproj gets a project.assets.json and the loader builds
            // a compilation for it; the missing ProjectReference is the only unresolved edge.
            Restore(
                appDirectory
                    .FullName);

            return new DegradationFixture(
                appFilePath: appFilePath,
                appProjectPath: Path
                    .GetFullPath(
                        appProjectPath),
                rootDirectory: rootDirectory);
        }

        // Restores <paramref name="projectDirectory"/> with TMPDIR forced to /var/tmp so the
        // restore's scratch space also stays off the /tmp tmpfs. A dangling ProjectReference
        // does not fail `dotnet restore` of the referrer (restore resolves NuGet packages, not
        // project references), so assets are produced and the referrer still builds.
        private static void Restore(
            string projectDirectory)
            => RunRestore(
                "restore",
                projectDirectory);

        private static void RunRestore(
            string arguments,
            string projectDirectory)
        {
            ProcessStartInfo processStartInfo
                = new(
                    "dotnet",
                    arguments)
                {
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    WorkingDirectory = projectDirectory,
                };

            processStartInfo
                .Environment["TMPDIR"]
                = "/var/tmp";

            using var process
                = Process
                    .Start(
                        processStartInfo)!;

            process
                .WaitForExit();
        }

        // Lays out a workspace where one project is fully loadable (Sound) and a peer
        // project has a well-formed .csproj but a corrupt assets file — so the loader
        // classifies the peer Failed while the Sound project remains Sound:
        //   Sound/Sound.csproj  — standalone; well-formed, fabricated non-stale assets
        //   Broken/Broken.csproj — well-formed, non-stale but CORRUPT assets (invalid JSON)
        //   Cycle.sln           — lists both so Load sees them from either file
        //
        // The corrupt assets.json is still NEWER than the .csproj, so IsAssetsStale is
        // false for Broken — the loader never fires a restore and avoids trying to repair
        // the corruption. AssetsFile.Parse throws JsonException when it reads the corrupt
        // file, which LoadOneProject catches and converts to a Failed outcome. Sound is
        // entirely independent and builds a Sound compilation whose AssemblyName is the
        // project name stem (fabricated assets have no project.restore.projectName, so
        // the loader falls back to the .csproj file name: "Sound"). That is the test's
        // discriminator: "Sound" ≠ "Csf.Workspace.FileSet" (the BCL-only fallback's name).
        public static DegradationFixture WithOneSoundOneBroken()
        {
            var directoryInfo
                = CreateVarTmpSubdirectory();

            var soundProjectPath
                = WriteRestoredProject(
                    "Sound",
                    directoryInfo);

            var brokenProjectPath
                = WriteBrokenProject(
                    "Broken",
                    directoryInfo);

            WriteSolution(
                directoryInfo,
                brokenProjectPath,
                soundProjectPath);

            return new DegradationFixture(
                brokenFilePath: Path
                    .Combine(
                        Path
                            .GetDirectoryName(
                                brokenProjectPath)!,
                        "Broken.cs"),
                brokenProjectPath: brokenProjectPath,
                rootDirectory: directoryInfo,
                soundAssemblyName: Path
                    .GetFileNameWithoutExtension(
                        soundProjectPath),
                soundFilePath: Path
                    .Combine(
                        Path
                            .GetDirectoryName(
                                soundProjectPath)!,
                        "Sound.cs"),
                soundProjectPath: soundProjectPath);
        }

        // Writes <paramref name="projectName"/>'s .csproj, one .cs source, and a non-stale
        // obj/project.assets.json whose content is INVALID JSON — so RestoreInvoker.IsAssetsStale
        // returns false (the file exists and is newer than the .csproj) but AssetsFile.Parse
        // throws JsonException, which LoadOneProject catches and converts to a Failed outcome.
        // This gives us a cleanly-Failed project without triggering a restore.
        private static string WriteBrokenProject(
            string projectName,
            DirectoryInfo rootDirectory)
        {
            var projectDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                rootDirectory
                                    .FullName,
                                projectName));

            var projectPath
                = Path
                    .Combine(
                        projectDirectory
                            .FullName,
                        $"{projectName}.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            projectDirectory
                                .FullName,
                            $"{projectName}.cs"),
                    $"namespace {projectName}; public class {projectName}Type {{ }}");

            var objDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                projectDirectory
                                    .FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    "THIS IS NOT VALID JSON {{{{ corrupt assets file");

            // Newer than the .csproj so IsAssetsStale is false — the loader reads (and fails
            // to parse) the corrupt file instead of firing a restore.
            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            projectPath)
                        .AddMinutes(
                            1));

            return Path
                .GetFullPath(
                    projectPath);
        }

        // Lays out a workspace with a single project whose .csproj has a
        // ProjectReference pointing to its OWN .csproj path (a self-loop):
        //   Solo/Solo.csproj — references itself; well-formed, fabricated assets
        //   Cycle.sln        — lists Solo so Load sees it
        //
        // The self-loop makes Solo a non-trivial singleton SCC, so CycleAwareOutcome
        // forces it Degraded with "participates in a project reference cycle".
        // Assets are fabricated (not restored) — the same idiom as WithTwoProjectCycle.
        public static DegradationFixture WithSelfReferencingProject()
        {
            var directoryInfo
                = CreateVarTmpSubdirectory();

            var soloDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                directoryInfo
                                    .FullName,
                                "Solo"));

            var soloProjectPath
                = Path
                    .Combine(
                        soloDirectory
                            .FullName,
                        "Solo.csproj");

            // The ProjectReference points to THIS project's own .csproj — the self-loop.
            File
                .WriteAllText(
                    soloProjectPath,
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="Solo.csproj" /></ItemGroup>
                </Project>
                """);

            var soloFilePath
                = Path
                    .Combine(
                        soloDirectory
                            .FullName,
                        "Solo.cs");

            File
                .WriteAllText(
                    soloFilePath,
                    "namespace Solo; public class SoloType { }");

            var objDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                soloDirectory
                                    .FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            soloProjectPath
                = Path
                    .GetFullPath(
                        soloProjectPath);

            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            soloProjectPath)
                        .AddMinutes(
                            1));

            WriteSolution(
                directoryInfo,
                soloProjectPath);

            return new DegradationFixture(
                rootDirectory: directoryInfo,
                soloFilePath: soloFilePath,
                soloProjectPath: soloProjectPath);
        }

        // Lays out a workspace with a genuine project-reference CYCLE plus a standalone:
        //   A/A.csproj  — references B (well-formed, fabricated assets)
        //   B/B.csproj  — references A (well-formed, fabricated assets) → A <-> B is a cycle
        //   C/C.csproj  — standalone, references neither
        //   Cycle.sln   — lists A, B, C so Load sees all three from C's file alone
        //
        // Assets are FABRICATED (a non-stale obj/project.assets.json each), never restored:
        // `dotnet restore` refuses a literal reference cycle, and fabricated assets are fully
        // deterministic (no machine/network dependence) — the same idiom ProjectLoaderTests
        // uses for its in-set-reference tests. The cycle lives purely in the .csproj
        // ProjectReference edges, which is all the loader's SCC ordering reads.
        public static DegradationFixture WithTwoProjectCycle()
        {
            var directoryInfo
                = CreateVarTmpSubdirectory();

            var aProjectPath
                = WriteRestoredProject(
                    "A",
                    directoryInfo,
                    "B");

            var bProjectPath
                = WriteRestoredProject(
                    "B",
                    directoryInfo,
                    "A");

            var cProjectPath
                = WriteRestoredProject(
                    "C",
                    directoryInfo);

            WriteSolution(
                directoryInfo,
                aProjectPath,
                bProjectPath,
                cProjectPath);

            return new DegradationFixture(
                cFilePath: Path
                    .Combine(
                        Path
                            .GetDirectoryName(
                                cProjectPath)!,
                        "C.cs"),
                cProjectPath: cProjectPath,
                rootDirectory: directoryInfo);
        }

        // A temp directory under /var/tmp (the main drive), NOT Directory.CreateTempSubdirectory's
        // /tmp — a small tmpfs that a real `dotnet restore` (obj/, NuGet assets) can fill.
        private static DirectoryInfo CreateVarTmpSubdirectory()
            => Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            "/var/tmp",
                            $"csf-degradation-{Path.GetRandomFileName()}"));

        // Writes <paramref name="projectName"/>'s .csproj (with a ProjectReference to each
        // name in <paramref name="referencedProjectNames"/>), one .cs source, and a non-stale
        // fabricated obj/project.assets.json — so the loader treats it as already restored
        // without invoking `dotnet restore` (which a reference cycle would refuse). Returns the
        // absolute .csproj path.
        private static string WriteRestoredProject(
            string projectName,
            DirectoryInfo rootDirectory,
            params string[] referencedProjectNames)
        {
            var projectDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                rootDirectory
                                    .FullName,
                                projectName));

            var projectReferenceItems
                = string
                    .Concat(
                        referencedProjectNames
                            .Select(
                                referencedProjectName => $"""<ItemGroup><ProjectReference Include="..\{referencedProjectName}\{referencedProjectName}.csproj" /></ItemGroup>"""));

            var projectPath
                = Path
                    .Combine(
                        projectDirectory
                            .FullName,
                        $"{projectName}.csproj");

            File
                .WriteAllText(
                    projectPath,
                    $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  {projectReferenceItems}
                </Project>
                """);

            File
                .WriteAllText(
                    Path
                        .Combine(
                            projectDirectory
                                .FullName,
                            $"{projectName}.cs"),
                    $"namespace {projectName}; public class {projectName}Type {{ }}");

            var objDirectory
                = Directory
                    .CreateDirectory(
                        Path
                            .Combine(
                                projectDirectory
                                    .FullName,
                                "obj"));

            var assetsPath
                = Path
                    .Combine(
                        objDirectory
                            .FullName,
                        "project.assets.json");

            File
                .WriteAllText(
                    assetsPath,
                    """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            // Newer than the .csproj so RestoreInvoker.IsAssetsStale is false — the loader
            // reads the fabricated assets and never fires a (cycle-refusing) restore.
            File
                .SetLastWriteTimeUtc(
                    assetsPath,
                    File
                        .GetLastWriteTimeUtc(
                            projectPath)
                        .AddMinutes(
                            1));

            return Path
                .GetFullPath(
                    projectPath);
        }

        // Writes a minimal Cury.sln at the workspace root listing every project in
        // <paramref name="projectPaths"/>, so SolutionLocator returns all of them for a
        // format scope that names just one project's file. The project-line GUIDs are
        // placeholders — SolutionFile.ProjectPaths reads only the relative path field.
        private static void WriteSolution(
            DirectoryInfo rootDirectory,
            params string[] projectPaths)
        {
            var projectLines
                = string
                    .Concat(
                        projectPaths
                            .Select(
                                projectPath => SolutionProjectLine(
                                    projectPath,
                                    rootDirectory)));

            File
                .WriteAllText(
                    Path
                        .Combine(
                            rootDirectory
                                .FullName,
                            "Cycle.sln"),
                    $"""
                Microsoft Visual Studio Solution File, Format Version 12.00
                {projectLines}
                """);
        }

        private static string SolutionProjectLine(
            string projectPath,
            DirectoryInfo rootDirectory)
        {
            var relativePath
                = Path
                    .GetRelativePath(
                        rootDirectory
                            .FullName,
                        projectPath);

            var projectName
                = Path
                    .GetFileNameWithoutExtension(
                        projectPath);

            // Built with explicit braces (not a raw-string literal) so the .sln line's
            // own {GUID} braces never collide with interpolation escaping. The
            // project-type GUID is the standard C# project kind; SolutionFile.ProjectPaths
            // only reads the second quoted field (the relative path), so the GUIDs can be
            // any well-formed value.
            return "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \""
                + projectName
                + "\", \""
                + relativePath
                + "\", \"{"
                + Guid.NewGuid()
                + "}\"\nEndProject\n";
        }
    }
}

// The global-static SemanticModelProvider.SetActiveWorkspace must not overlap with any
// other test that calls the bare ForSingleTree(SyntaxTree) overload (which reads that
// state). The [Collection] attribute serialises this class against every other class
// sharing the "ActiveWorkspace" collection so the global state is never read concurrently
// by a sibling test.
[Collection("ActiveWorkspace")]
public sealed class ProjectLoaderSoundWithFailedPeerTests
{
    // END-TO-END proof that a Sound project's file keeps a RICH per-project semantic model
    // even when a peer project failed to load. Without the loader's graceful degradation a
    // failed peer would prevent the workspace from publishing any model at all, and every
    // file would fall back to the BCL-only compilation. With it, Sound's file is bound to
    // a compilation whose AssemblyName is the project's own name — a concrete proof that
    // SemanticModelProvider picked the per-project model rather than the BCL-only fallback
    // (whose AssemblyName is the constant "Csf.Workspace.FileSet").
    [Fact]
    public void A_Sound_Projects_File_Binds_Against_Its_Project_Model_Despite_A_Failed_Peer()
    {
        using var degradationFixture
            = ProjectLoaderDegradationTests
                .DegradationFixture
                .WithOneSoundOneBroken();

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        degradationFixture
                            .SoundFilePath,
                        degradationFixture
                            .BrokenFilePath,
                    ]);

        Assert
            .NotNull(
                loadResult
                    .Model);

        AssertBrokenProjectFailed(
            degradationFixture,
            loadResult);

        AssertSoundProjectSound(
            degradationFixture,
            loadResult);

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: loadResult
                    .Model);

        try
        {
            AssertSoundFileBindsToProjectModel(
                degradationFixture);
        }
        finally
        {
            // ALWAYS reset: this global static must not leak into concurrently-running tests.
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null);
        }
    }

    private static void AssertBrokenProjectFailed(
        ProjectLoaderDegradationTests.DegradationFixture degradationFixture,
        LoadResult loadResult)
        => Assert
            .Equal(
                ProjectSoundness.Failed,
                loadResult
                    .Model!
                    .Outcomes
                    .Single(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            == degradationFixture
                                .BrokenProjectPath)
                    .Soundness);

    private static void AssertSoundProjectSound(
        ProjectLoaderDegradationTests.DegradationFixture degradationFixture,
        LoadResult loadResult)
        => Assert
            .Equal(
                ProjectSoundness.Sound,
                loadResult
                    .Model!
                    .Outcomes
                    .Single(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            == degradationFixture
                                .SoundProjectPath)
                    .Soundness);

    // PROOF it is the per-project model, not the BCL-only fallback: the compilation's
    // AssemblyName equals the Sound project's own name (fabricated assets carry no
    // project.restore.projectName, so the loader falls back to the .csproj filename
    // stem). The BCL-only fallback's AssemblyName is the constant "Csf.Workspace.FileSet",
    // which is entirely different — so this assertion FAILS if SetActiveWorkspace was not
    // called or the model lookup missed the workspace and returned the fallback instead.
    private static void AssertSoundFileBindsToProjectModel(
        ProjectLoaderDegradationTests.DegradationFixture degradationFixture)
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    File
                        .ReadAllText(
                            degradationFixture
                                .SoundFilePath),
                    path: degradationFixture
                        .SoundFilePath);

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        Assert
            .Equal(
                degradationFixture
                    .SoundAssemblyName,
                semanticModel
                    .Compilation
                    .AssemblyName);
    }
}
