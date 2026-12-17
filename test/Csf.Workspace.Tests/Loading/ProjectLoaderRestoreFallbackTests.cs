using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderRestoreFallbackTests
{
    // END-TO-END proof of the per-project restore fallback. Real-world trigger: a
    // fresh clone of a `.slnx`-only repo under a global.json pinning an SDK older
    // than 9.0.200 — `dotnet restore <solution>` fails with MSB4068 (that SDK cannot
    // parse `.slnx`), so every project stays assets-less, ALL classify Failed, and
    // the workspace silently degrades to file-only. The fixture reproduces that
    // shape deterministically on ANY SDK with a header-less `.sln`:
    // SolutionFile.ProjectPaths' project-line regex still lists App.csproj (so
    // SolutionLocator returns a solution-backed scope), but `dotnet restore` of the
    // solution itself fails with MSB5010 on every SDK — a `.slnx` fixture would
    // silently stop exercising the fallback once the repo's pinned SDK understands
    // `.slnx`. Without the fallback the load collapses to file-only (null model);
    // with it App restores individually and loads Sound. Restores under /var/tmp
    // (NOT the /tmp tmpfs) with a unique root per run, so RestoreInvoker's
    // process-wide stat cache never carries answers across test runs.
    [Fact]
    public void A_Failed_Solution_Restore_Falls_Back_To_Restoring_Each_Stale_Project()
    {
        var rootDirectory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            "/var/tmp",
                            $"csf-restore-fallback-{Path.GetRandomFileName()}"));

        try
        {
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

            // A solution file WITHOUT the "Microsoft Visual Studio Solution File"
            // format header: SolutionFile.ProjectPaths' regex still extracts the
            // App project line, but `dotnet restore` of the solution rejects the
            // file (MSB5010) on every SDK — the deterministic stand-in for the
            // slnx-on-an-older-SDK failure. No obj/ exists anywhere, so App is
            // stale and ONLY the per-project fallback can produce its assets.
            File
                .WriteAllText(
                    Path
                        .Combine(
                            rootDirectory
                                .FullName,
                            "Broken.sln"),
                    "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App/App.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\nEndProject\n");

            var loadResult
                = ProjectLoader
                    .Load(
                        [
                            appFilePath
                        ]);

            Assert
                .True(
                    File
                        .Exists(
                            RestoreInvoker
                                .AssetsPathFor(
                                    appProjectPath)));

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
                                == Path
                                    .GetFullPath(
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
