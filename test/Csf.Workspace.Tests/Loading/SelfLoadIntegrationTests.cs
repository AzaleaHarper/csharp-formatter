using System.IO;
using System.Linq;
using Csf.Workspace.Loading;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class SelfLoadIntegrationTests
{
    [Fact]
    public void Load_Of_The_Csf_Repo_Produces_A_Compilation_That_Resolves_A_Roslyn_Type()
    {
        var repoRoot = RepoRoot();

        if (repoRoot is null)
        {
            // Not running inside the csf repo checkout — nothing to integration-test.
            return;
        }

        var aFormattedFile = Path.Combine(
            repoRoot,
            "src",
            "Csf.Workspace",
            "FileSetCompilation.cs");

        var loadResult = ProjectLoader.Load(
            [
                aFormattedFile]);

        Assert.True(
            loadResult
                .ReorderEnabled,
            loadResult
                .DisabledReason);

        var compilation
            = loadResult
                .Model!
                .Compilations
                .Single()
                .Compilation;

        // CSharpCompilation is a Roslyn (NuGet package) type. Resolving it proves the
        // package reference from project.assets.json reached the compilation.
        var roslynType
            = compilation
                .GetTypeByMetadataName(
                    "Microsoft.CodeAnalysis.CSharp.CSharpCompilation");

        Assert.NotNull(
            roslynType);

        Assert.NotEqual(
            TypeKind.Error,
            roslynType!
                .TypeKind);
    }

    // Walks up from the test assembly looking for the repo's Csf.sln.
    private static string? RepoRoot()
    {
        var directory = Path.GetDirectoryName(
            typeof(SelfLoadIntegrationTests)
                .Assembly
                .Location);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory, "Csf.sln")))
            {
                return directory;
            }

            directory = Path.GetDirectoryName(
                directory);
        }

        return null;
    }
}
