using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderRestoreFallbackTests
{
    // The per-project restore fallback. The real trigger is a fresh clone of a `.slnx`-only repo
    // under a global.json pinning an SDK older than 9.0.200: `dotnet restore <solution>` fails with
    // MSB4068, every project stays assets-less and Failed, and the workspace silently degrades to
    // file-only. A header-less `.sln` reproduces that on any SDK: SolutionFile.ProjectPaths still
    // lists App.csproj, but restoring the solution fails with MSB5010 (a `.slnx` fixture would stop
    // exercising the fallback once the pinned SDK understands `.slnx`). Restores under /var/tmp
    // (not the /tmp tmpfs) with a unique root per run, so RestoreInvoker's process-wide stat cache
    // never carries answers across runs.
    [Fact]
    public void A_Failed_Solution_Restore_Falls_Back_To_Restoring_Each_Stale_Project()
    {
        var rootDirectory
            = Directory.CreateDirectory(
                Path.Combine(
                    "/var/tmp",
                    $"csf-restore-fallback-{Path.GetRandomFileName()}"));

        try
        {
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
                </Project>
                """);

            var appFilePath
                = Path.Combine(
                    appDirectory.FullName,
                    "Program.cs");

            File.WriteAllText(
                appFilePath,
                "class Program { static void Main() { } }");

            // No "Microsoft Visual Studio Solution File" header: SolutionFile.ProjectPaths still
            // extracts the App project line, but `dotnet restore` rejects the solution (MSB5010) on
            // every SDK. No obj/ exists, so App is stale and only the per-project fallback can
            // produce its assets.
            File.WriteAllText(
                Path.Combine(
                    rootDirectory.FullName,
                    "Broken.sln"),
                "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App/App.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n");

            var loadResult
                = ProjectLoader.Load(
                    [
                        appFilePath,
                    ]);

            Assert.True(
                File.Exists(
                    RestoreInvoker.AssetsPathFor(
                        appProjectPath)));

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
                            == Path.GetFullPath(
                                appProjectPath))
                    .Soundness);
        }
        finally
        {
            rootDirectory
                .Delete(
                    recursive: true);
        }
    }
}
