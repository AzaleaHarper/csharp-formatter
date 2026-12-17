using System.Diagnostics;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderDegradationTests
{
    // With no .sln, DrainProjectGraph walks the project-reference graph and parses each .csproj it
    // finds. A malformed one must cost only that project: the rest of the workspace still loads.
    [Fact]
    public void A_Malformed_Csproj_On_The_Graph_Walk_Path_Degrades_That_Project_Not_The_Whole_Run()
    {
        using var degradationFixture = DegradationFixture.WithMalformedGraphReference();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.AppFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        Assert.Contains(
            degradationFixture.AppProjectPath,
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
        using var
            degradationFixture = DegradationFixture.WithMissingReference();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.AppFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        var projectLoadOutcome
            = loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.AppProjectPath);

        Assert.Equal(
            ProjectSoundness.Degraded,
            projectLoadOutcome.Soundness);
    }

    // In a genuine project-reference cycle (A <-> B) only the cycle members are Degraded; the
    // acyclic remainder (C) builds in dependency order and stays Sound. Flattening the whole set
    // into one parallel level instead would let C build before its dependencies and be falsely
    // Degraded. The .sln makes Load see A, B and C although C, the file being formatted, references
    // neither.
    [Fact]
    public void A_Project_Cycle_Degrades_Its_Members_And_Loads_The_Acyclic_Remainder()
    {
        using var degradationFixture = DegradationFixture.WithTwoProjectCycle();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.CFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        Assert.Equal(
            ProjectSoundness.Sound,
            loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.CProjectPath)
                .Soundness);

        // Degraded with the cycle detail specifically: a flat-level fallback would degrade A and B
        // through the ordinary "references did not resolve" path without attributing the cycle.
        Assert.All(
            loadResult
                .Model
                .Outcomes
                .Where(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        != degradationFixture.CProjectPath),
            outcome =>
            {
                Assert.Equal(
                    ProjectSoundness.Degraded,
                    outcome.Soundness);

                Assert.Equal(
                    "participates in a project reference cycle",
                    outcome.Detail);
            });
    }

    // A project referencing its own .csproj is a self-loop: a non-trivial singleton SCC, which
    // CycleAwareOutcome forces Degraded with the cycle detail.
    [Fact]
    public void A_Self_Referencing_Project_Is_Degraded_As_A_Cycle()
    {
        using var degradationFixture = DegradationFixture.WithSelfReferencingProject();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.SoloFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        var projectLoadOutcome
            = loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.SoloProjectPath);

        Assert.Equal(
            ProjectSoundness.Degraded,
            projectLoadOutcome.Soundness);

        Assert.Equal(
            "participates in a project reference cycle",
            projectLoadOutcome.Detail);
    }

    // The condensation DAG has Core at level 0 and the {A, B} SCC at level 1: Core must stay Sound
    // while A and B are Degraded.
    [Fact]
    public void An_Acyclic_Project_A_Cycle_Depends_On_Stays_Sound_While_The_Cycle_Is_Degraded()
    {
        using var degradationFixture = DegradationFixture.WithCycleDependingOnAcyclicProject();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.CoreFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        Assert.Equal(
            ProjectSoundness.Sound,
            loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.CoreProjectPath)
                .Soundness);

        Assert.All(
            loadResult
                .Model
                .Outcomes
                .Where(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        != degradationFixture.CoreProjectPath),
            outcome => Assert.Equal(
                ProjectSoundness.Degraded,
                outcome.Soundness));
    }

    [Fact]
    public void An_Analyzer_ProjectReference_Does_Not_Degrade_The_Referrer()
    {
        // The analyzer project is even missing, but a ReferenceOutputAssembly="false" reference is
        // a build-only edge, not a compile reference, so the loader skips it and App stays Sound
        // (unlike WithMissingReference).
        using var
            degradationFixture = DegradationFixture.WithAnalyzerReference();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.AppFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        var projectLoadOutcome
            = loadResult
                .Model
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.AppProjectPath);

        Assert.Equal(
            ProjectSoundness.Sound,
            projectLoadOutcome.Soundness);
    }

    // Builds the on-disk workspaces these tests load, restoring under /var/tmp (not the /tmp tmpfs)
    // and deleting them on Dispose. Internal so ProjectLoaderSoundWithFailedPeerTests, outside this
    // class in the "ActiveWorkspace" collection, can use it too.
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

        // App.csproj (net9.0) whose only ProjectReference is an analyzer, build-only reference
        // (ReferenceOutputAssembly="false", OutputItemType="Analyzer") to a missing project. It
        // contributes no compile-time types, so App stays Sound. The real-world shape is an in-repo
        // netstandard2.0 analyzer referenced from net{N} consumers.
        public static DegradationFixture WithAnalyzerReference()
        {
            var rootDirectory
                = CreateVarTmpSubdirectory();

            var appDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        "App"));

            var appProjectPath
                = Path.Combine(
                    appDirectory.FullName,
                    "App.csproj");

            File.WriteAllText(
                appProjectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Analyzers\Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" /></ItemGroup>
                </Project>
                """);

            var appFilePath
                = Path.Combine(
                    appDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                appFilePath,
                "class Program { static void Main() { } }");

            Restore(
                appDirectory.FullName);

            return new DegradationFixture(
                appFilePath: appFilePath,
                appProjectPath: Path.GetFullPath(
                    appProjectPath),
                rootDirectory: rootDirectory);
        }

        // Lays out a genuine A <-> B cycle that depends on an acyclic Core:
        //   Core/Core.csproj — no references
        //   A/A.csproj       — references B and Core
        //   B/B.csproj       — references A and Core
        //   Cycle.sln        — lists Core, A, B so Load sees all three from Core's file alone
        // Assets are fabricated, as in WithTwoProjectCycle.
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
                coreFilePath: Path.Combine(
                    Path.GetDirectoryName(
                        coreProjectPath)!,
                    "Core.cs"),
                coreProjectPath: coreProjectPath,
                rootDirectory: directoryInfo);
        }

        // A no-.sln workspace:
        //   App/App.csproj       — restored; has a ProjectReference to Broken.csproj
        //   Broken/Broken.csproj — exists but holds truncated, invalid XML
        //
        // App is restored with --no-dependencies before Broken.csproj exists, so the restore
        // succeeds; Broken is written afterwards so File.Exists is true on the graph walk and
        // ProjectFile.Parse throws XmlException there, the case DrainProjectGraph must contain.
        public static DegradationFixture WithMalformedGraphReference()
        {
            var rootDirectory
                = CreateVarTmpSubdirectory();

            var appDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        "App"));

            var brokenDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        "Broken"));

            var appProjectPath
                = Path.Combine(
                    appDirectory.FullName,
                    "App.csproj");

            File.WriteAllText(
                appProjectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Broken\Broken.csproj" /></ItemGroup>
                </Project>
                """);

            var appFilePath
                = Path.Combine(
                    appDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                appFilePath,
                "class Program { static void Main() { } }");

            // --no-dependencies keeps dotnet restore from parsing the not-yet-present Broken
            // project.
            RestoreNoDependencies(
                appDirectory.FullName);

            File.WriteAllText(
                Path.Combine(
                    brokenDirectory.FullName,
                    "Broken.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\"><TRUNCATED");

            return new DegradationFixture(
                appFilePath: appFilePath,
                appProjectPath: Path.GetFullPath(
                    appProjectPath),
                rootDirectory: rootDirectory);
        }

        // Restores <paramref name="projectDirectory"/> without parsing referenced projects, so a
        // referrer of an absent or malformed .csproj still gets its project.assets.json.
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
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        "App"));

            var appProjectPath
                = Path.Combine(
                    appDirectory.FullName,
                    "App.csproj");

            File.WriteAllText(
                appProjectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="..\Missing\Missing.csproj" /></ItemGroup>
                </Project>
                """);

            var appFilePath
                = Path.Combine(
                    appDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                appFilePath,
                "class Program { static void Main() { } }");

            // A real restore, so the missing ProjectReference is App's only unresolved edge.
            Restore(
                appDirectory.FullName);

            return new DegradationFixture(
                appFilePath: appFilePath,
                appProjectPath: Path.GetFullPath(
                    appProjectPath),
                rootDirectory: rootDirectory);
        }

        // Restores <paramref name="projectDirectory"/> with TMPDIR forced to /var/tmp so the
        // restore's scratch space also stays off the /tmp tmpfs. A dangling ProjectReference does
        // not fail the restore (it resolves NuGet packages, not project references).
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

            processStartInfo.Environment["TMPDIR"]
                = "/var/tmp";

            using var process
                = Process.Start(
                    processStartInfo)!;

            process.WaitForExit();
        }

        // Lays out a Sound project and a peer whose assets file is corrupt, so the peer is Failed:
        //   Sound/Sound.csproj   — standalone; fabricated non-stale assets
        //   Broken/Broken.csproj — non-stale but corrupt assets (invalid JSON)
        //   Cycle.sln            — lists both so Load sees them from either file
        // The corrupt file is newer than the .csproj, so no restore fires to repair it. With no
        // project.restore.projectName in the fabricated assets, Sound's AssemblyName is its file
        // stem "Sound", which tells it apart from the BCL-only fallback's "Csf.Workspace.FileSet".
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
                brokenFilePath: Path.Combine(
                    Path.GetDirectoryName(
                        brokenProjectPath)!,
                    "Broken.cs"),
                brokenProjectPath: brokenProjectPath,
                rootDirectory: directoryInfo,
                soundAssemblyName: Path.GetFileNameWithoutExtension(
                    soundProjectPath),
                soundFilePath: Path.Combine(
                    Path.GetDirectoryName(
                        soundProjectPath)!,
                    "Sound.cs"),
                soundProjectPath: soundProjectPath);
        }

        // Writes <paramref name="projectName"/>'s .csproj, one .cs source and a non-stale
        // obj/project.assets.json holding invalid JSON: no restore fires, AssetsFile.Parse throws
        // and the project is Failed.
        private static string WriteBrokenProject(
            string projectName,
            DirectoryInfo rootDirectory)
        {
            var projectDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        projectName));

            var projectPath
                = Path.Combine(
                    projectDirectory.FullName,
                    $"{projectName}.csproj");

            File.WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    projectDirectory.FullName,
                    $"{projectName}.cs"),
                $"namespace {projectName}; public class {projectName}Type {{ }}");

            var objDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        projectDirectory.FullName,
                        "obj"));

            var assetsPath
                = Path.Combine(
                    objDirectory.FullName,
                    "project.assets.json");

            File.WriteAllText(
                assetsPath,
                "THIS IS NOT VALID JSON {{{{ corrupt assets file");

            // Newer than the .csproj, so the loader reads (and fails to parse) the corrupt file
            // instead of restoring.
            File.SetLastWriteTimeUtc(
                assetsPath,
                File.GetLastWriteTimeUtc(
                    projectPath)
                    .AddMinutes(
                        1));

            return Path.GetFullPath(
                projectPath);
        }

        // Lays out a single project whose ProjectReference points at its own .csproj (a self-loop):
        //   Solo/Solo.csproj — references itself
        //   Cycle.sln        — lists Solo so Load sees it
        // Assets are fabricated, as in WithTwoProjectCycle.
        public static DegradationFixture WithSelfReferencingProject()
        {
            var directoryInfo
                = CreateVarTmpSubdirectory();

            var soloDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        directoryInfo.FullName,
                        "Solo"));

            var soloProjectPath
                = Path.Combine(
                    soloDirectory.FullName,
                    "Solo.csproj");

            File.WriteAllText(
                soloProjectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><ProjectReference Include="Solo.csproj" /></ItemGroup>
                </Project>
                """);

            var soloFilePath
                = Path.Combine(
                    soloDirectory.FullName,
                    "Solo.cs");

            File.WriteAllText(
                soloFilePath,
                "namespace Solo; public class SoloType { }");

            var objDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        soloDirectory.FullName,
                        "obj"));

            var assetsPath
                = Path.Combine(
                    objDirectory.FullName,
                    "project.assets.json");

            File.WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            soloProjectPath
                = Path.GetFullPath(
                    soloProjectPath);

            File.SetLastWriteTimeUtc(
                assetsPath,
                File.GetLastWriteTimeUtc(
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

        // Lays out a genuine project-reference cycle plus a standalone project:
        //   A/A.csproj  — references B
        //   B/B.csproj  — references A
        //   C/C.csproj  — references neither
        //   Cycle.sln   — lists A, B, C so Load sees all three from C's file alone
        //
        // Assets are fabricated (a non-stale obj/project.assets.json each), never restored: `dotnet
        // restore` refuses a reference cycle, and fabricated assets do not depend on the machine or
        // network. The cycle lives only in the ProjectReference edges, which is all the loader's
        // SCC ordering reads.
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
                cFilePath: Path.Combine(
                    Path.GetDirectoryName(
                        cProjectPath)!,
                    "C.cs"),
                cProjectPath: cProjectPath,
                rootDirectory: directoryInfo);
        }

        // A temp directory under /var/tmp (the main drive), NOT Directory.CreateTempSubdirectory's
        // /tmp — a small tmpfs that a real `dotnet restore` (obj/, NuGet assets) can fill.
        private static DirectoryInfo CreateVarTmpSubdirectory()
            => Directory.CreateDirectory(
                Path.Combine(
                    "/var/tmp",
                    $"csf-degradation-{Path.GetRandomFileName()}"));

        // Writes <paramref name="projectName"/>'s .csproj (referencing each of
        // <paramref name="referencedProjectNames"/>), one .cs source and a non-stale fabricated
        // obj/project.assets.json, so the loader never runs `dotnet restore` (which a cycle would
        // make fail). Returns the absolute .csproj path.
        private static string WriteRestoredProject(
            string projectName,
            DirectoryInfo rootDirectory,
            params string[] referencedProjectNames)
        {
            var projectDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        rootDirectory.FullName,
                        projectName));

            var projectReferenceItems
                = string.Concat(
                    referencedProjectNames
                        .Select(
                            referencedProjectName => $"""<ItemGroup><ProjectReference Include="..\{referencedProjectName}\{referencedProjectName}.csproj" /></ItemGroup>"""));

            var projectPath
                = Path.Combine(
                    projectDirectory.FullName,
                    $"{projectName}.csproj");

            File.WriteAllText(
                projectPath,
                $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  {projectReferenceItems}
                </Project>
                """);

            File.WriteAllText(
                Path.Combine(
                    projectDirectory.FullName,
                    $"{projectName}.cs"),
                $"namespace {projectName}; public class {projectName}Type {{ }}");

            var objDirectory
                = Directory.CreateDirectory(
                    Path.Combine(
                        projectDirectory.FullName,
                        "obj"));

            var assetsPath
                = Path.Combine(
                    objDirectory.FullName,
                    "project.assets.json");

            File.WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

            // Newer than the .csproj, so the loader never fires a (cycle-refusing) restore.
            File.SetLastWriteTimeUtc(
                assetsPath,
                File.GetLastWriteTimeUtc(
                    projectPath)
                    .AddMinutes(
                        1));

            return Path.GetFullPath(
                projectPath);
        }

        // Writes Cycle.sln at the workspace root listing every project in
        // <paramref name="projectPaths"/>, so SolutionLocator returns all of them for a scope that names one
        // project's file.
        private static void WriteSolution(
            DirectoryInfo rootDirectory,
            params string[] projectPaths)
        {
            var projectLines
                = string.Concat(
                    projectPaths
                        .Select(
                            projectPath => SolutionProjectLine(
                                projectPath,
                                rootDirectory)));

            File.WriteAllText(
                Path.Combine(
                    rootDirectory.FullName,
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
                = Path.GetRelativePath(
                    rootDirectory.FullName,
                    projectPath);

            var projectName
                = Path.GetFileNameWithoutExtension(
                    projectPath);

            // Explicit braces rather than a raw string, so the .sln line's {GUID} braces never
            // collide with interpolation escaping. SolutionFile.ProjectPaths reads only the
            // relative path field, so the GUIDs can be any well-formed value.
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

[Collection("ActiveWorkspace")]
public sealed class ProjectLoaderSoundWithFailedPeerTests
{
    // A Sound project's file keeps its rich per-project model when a peer failed to load. Were a
    // failed peer to stop the model from being published, every file would fall back to the
    // BCL-only compilation, whose AssemblyName is "Csf.Workspace.FileSet".
    [Fact]
    public void A_Sound_Projects_File_Binds_Against_Its_Project_Model_Despite_A_Failed_Peer()
    {
        using var degradationFixture = ProjectLoaderDegradationTests.DegradationFixture.WithOneSoundOneBroken();

        var loadResult
            = ProjectLoader.Load(
                [
                    degradationFixture.SoundFilePath,
                    degradationFixture.BrokenFilePath,
                ]);

        Assert.NotNull(
            loadResult.Model);

        AssertBrokenProjectFailed(
            degradationFixture,
            loadResult);

        AssertSoundProjectSound(
            degradationFixture,
            loadResult);

        SemanticModelProvider.SetActiveWorkspace(
            workspace: loadResult.Model);

        try
        {
            AssertSoundFileBindsToProjectModel(
                degradationFixture);
        }
        finally
        {
            // Always reset: this global must not leak into other tests.
            SemanticModelProvider.SetActiveWorkspace(
                workspace: null);
        }
    }

    private static void AssertBrokenProjectFailed(
        ProjectLoaderDegradationTests.DegradationFixture degradationFixture,
        LoadResult loadResult)
        => Assert.Equal(
            ProjectSoundness.Failed,
            loadResult
                .Model!
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.BrokenProjectPath)
                .Soundness);

    private static void AssertSoundProjectSound(
        ProjectLoaderDegradationTests.DegradationFixture degradationFixture,
        LoadResult loadResult)
        => Assert.Equal(
            ProjectSoundness.Sound,
            loadResult
                .Model!
                .Outcomes
                .Single(
                    outcome => outcome
                        .Project
                        .ProjectFilePath
                        == degradationFixture.SoundProjectPath)
                .Soundness);

    // The per-project model, not the BCL-only fallback: with no project.restore.projectName in the
    // fabricated assets the AssemblyName is the .csproj file stem, while the fallback's is
    // "Csf.Workspace.FileSet". This fails if SetActiveWorkspace was not called or the lookup missed
    // the workspace.
    private static void AssertSoundFileBindsToProjectModel(
        ProjectLoaderDegradationTests.DegradationFixture degradationFixture)
    {
        var syntaxTree
            = CSharpSyntaxTree.ParseText(
                File.ReadAllText(
                    degradationFixture.SoundFilePath),
                path: degradationFixture.SoundFilePath);

        var semanticModel
            = SemanticModelProvider.ForSingleTree(
                syntaxTree);

        Assert.Equal(
            degradationFixture.SoundAssemblyName,
            semanticModel
                .Compilation
                .AssemblyName);
    }
}
