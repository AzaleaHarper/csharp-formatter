using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class SelfLoadIntegrationTests
{
    [Fact]
    public void Load_Of_The_Csf_Repo_Produces_A_Compilation_That_Resolves_A_Roslyn_Type()
    {
        var repoRoot
            = RepoRoot();

        if (repoRoot is null)
        {
            // Not running inside the csf repo checkout — nothing to integration-test.
            return;
        }

        var aFormattedFile
            = Path
                .Combine(
                    repoRoot,
                    "src",
                    "Csf.Workspace",
                    "FileSetCompilation.cs");

        var loadResult
            = ProjectLoader
                .Load(
                    [
                        aFormattedFile
                    ]);

        Assert
            .NotNull(
                loadResult.Model);

        Assert
            .All(
                loadResult
                    .Model
                    .Outcomes,
                outcome =>
                    Assert
                        .Equal(
                            ProjectSoundness.Sound,
                            outcome.Soundness));

        // csf is a multi-project solution: every src/ and test/ project compiles
        // independently after the per-(project, TFM) refactor. The file we asked
        // to format lives in Csf.Workspace, so we resolve types from THAT project's
        // compilation specifically.
        var cSharpCompilation
            = loadResult
                .Model
                .Compilations
                .Single(
                    projectCompilation =>
                        projectCompilation
                            .Project
                            .ProjectFilePath
                            .EndsWith(
                                "Csf.Workspace.csproj",
                                StringComparison.Ordinal))
                .Compilation;

        // CSharpCompilation is a Roslyn (NuGet package) type. Resolving it proves the
        // package reference from project.assets.json reached the compilation.
        var iNamedTypeSymbol
            = cSharpCompilation
                .GetTypeByMetadataName(
                    "Microsoft.CodeAnalysis.CSharp.CSharpCompilation");

        Assert
            .NotNull(
                iNamedTypeSymbol);

        Assert
            .NotEqual(
                TypeKind.Error,
                iNamedTypeSymbol.TypeKind);
    }

    // Walks up from the test assembly looking for the repo's Csf.sln.
    private static string? RepoRoot()
    {
        var startDirectory
            = Path
                .GetDirectoryName(
                    typeof(SelfLoadIntegrationTests)
                        .Assembly
                        .Location);

        if (startDirectory is null)
        {
            return null;
        }

        return DirectoryWalk
            .Ancestors(
                startDirectory)
            .FirstOrDefault(
                directory =>
                    File
                        .Exists(
                            Path
                                .Combine(
                                    directory,
                                    "Csf.sln")));
    }
}
