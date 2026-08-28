using Xunit;

namespace Csf.Workspace.Tests;

// Serialized against other tests that mutate SemanticModelProvider's process-global state
// (see ActiveWorkspaceCollection); the fingerprint field shares that lifetime.
[Collection("ActiveWorkspace")]
public class SemanticModelProviderFingerprintTests
{
    [Fact]
    public void CurrentWorkspaceFingerprint_Is_Null_When_No_Workspace_Has_Been_Published()
    {
        // Resetting publishes (workspace, fingerprint) = (null, null) — a hard reset.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        Assert
            .Null(
                SemanticModelProvider.CurrentWorkspaceFingerprint);
    }

    [Fact]
    public void CurrentWorkspaceFingerprint_Reflects_The_Published_Value()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: "0123456789abcdef0123456789abcdef01234567");

        Assert
            .Equal(
                "0123456789abcdef0123456789abcdef01234567",
                SemanticModelProvider.CurrentWorkspaceFingerprint);

        // Cleanup so other tests in this assembly see a clean slate.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
    }
}
