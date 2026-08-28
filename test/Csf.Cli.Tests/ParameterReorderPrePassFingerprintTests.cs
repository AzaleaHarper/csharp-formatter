using Csf.Workspace;
using Xunit;

namespace Csf.Cli.Tests;

// Serialized via the assembly-local ActiveWorkspaceCollection: this test mutates the
// process-global SemanticModelProvider static and must not overlap with future
// Csf.Cli.Tests classes that touch the same state (see #186).
[Collection("ActiveWorkspace")]
public class ParameterReorderPrePassFingerprintTests
{
    [Fact]
    public async Task RunAsync_Publishes_A_Fingerprint_When_A_Workspace_Loads()
    {
        // Start clean.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        var directoryInfo
            = Directory
                .CreateTempSubdirectory(
                    prefix: "csf-l1-prepass-fp-");

        try
        {
            var aPath
                = Path
                    .Combine(
                        directoryInfo.FullName,
                        "A.cs");

            File
                .WriteAllText(
                    Path
                        .Combine(
                            directoryInfo.FullName,
                            "Tiny.csproj"),
                    """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                </Project>
                """);

            File
                .WriteAllText(
                    aPath,
                    "namespace Tiny { class A { } }");

            var prePassResult
                = await ParameterReorderPrePass
                    .RunAsync(
                        [
                            aPath
                        ],
                        memberReorderEnabled: true,
                        parameterReorderEnabled: true);

            // Caller publishes post-await — under the AsyncLocal refactor (#207 M1),
            // writes inside an awaited callee don't flow back to the awaiter.
            if (prePassResult
                    .WorkspaceModel is not null)
            {
                SemanticModelProvider
                    .SetActiveWorkspace(
                        prePassResult.WorkspaceModel,
                        prePassResult.WorkspaceFingerprint);
            }

            Assert
                .NotNull(
                    SemanticModelProvider.CurrentWorkspaceFingerprint);

            Assert
                .Equal(
                    40,
                    SemanticModelProvider
                        .CurrentWorkspaceFingerprint
                        .Length);
        }
        finally
        {
            // Cleanup.
            SemanticModelProvider
                .SetActiveWorkspace(
                    workspace: null,
                    workspaceFingerprint: null);

            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
