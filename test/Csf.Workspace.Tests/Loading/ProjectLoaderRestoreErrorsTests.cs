using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class ProjectLoaderRestoreErrorsTests
{
    // A restore that fails (NU1101, the only package source an empty folder) still writes
    // project.assets.json, so the project loads; it must be Degraded with the restore's own error,
    // so the parameter reorder never runs silently over a compilation with a hole in it.
    [Fact]
    public void A_Project_Whose_Restore_Reports_An_Error_Loads_Degraded_With_That_Error()
    {
        var rootDirectory
            = Directory.CreateDirectory(
                Path.Combine(
                    "/var/tmp",
                    $"csf-restore-degraded-{Path.GetRandomFileName()}"));

        try
        {
            var projectPath
                = RestoreErrorFixture.Write(rootDirectory.FullName);

            var loadResult
                = ProjectLoader.Load(
                    [
                        Path.Combine(
                            Path.GetDirectoryName(projectPath)!,
                            "Program.cs"),
                    ]);

            Assert.True(
                File.Exists(
                    RestoreInvoker.AssetsPathFor(projectPath)));

            Assert.NotNull(loadResult.Model);

            var outcome
                = loadResult
                    .Model
                    .Outcomes
                    .Single(
                        outcome => outcome
                            .Project
                            .ProjectFilePath
                            == Path.GetFullPath(projectPath));

            Assert.Equal(
                ProjectSoundness.Degraded,
                outcome.Soundness);

            // An SDK with a library-packs folder is a source of its own beside the project's,
            // so the message may name it before `local`.
            Assert.Matches(
                @"^restore of App\.csproj reported NU1101: Unable to find package No\.Such\.Package\.Csf\. No packages exist with this id in source\(s\): (.+, )?local$",
                outcome.Detail);
        }
        finally
        {
            rootDirectory.Delete(recursive: true);
        }
    }
}
