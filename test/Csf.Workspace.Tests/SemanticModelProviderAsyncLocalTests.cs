using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// Pins the AsyncLocal-based per-context isolation of <c>SemanticModelProvider</c>'s
/// active-workspace state. Replaces the prior process-global static so the
/// multi-workspace daemon (gitea #207 M1) can serve concurrent format requests for
/// different workspaces without one request seeing another's workspace.
/// </summary>
public class SemanticModelProviderAsyncLocalTests
{
    [Fact]
    public async Task Child_Task_Inherits_Parent_Workspace()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: "PARENT");

        var observedByChild
            = await Task
                .Run(() => SemanticModelProvider.CurrentWorkspaceFingerprint);

        Assert
            .Equal(
                "PARENT",
                observedByChild);

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
    }

    [Fact]
    public async Task Concurrent_Reads_During_One_Shot_Parallel_Loop()
    {
        // Regression for the one-shot CLI's pattern (Program.cs's pre-pass sets the
        // workspace, then the parallel format loop reads it across N Task.Run
        // children). All children must see the parent's value, none must see null.
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: "ONE_SHOT");

        var observed
            = await Task
                .WhenAll(
                    Enumerable
                        .Range(
                            0,
                            32)
                        .Select(
                            _ =>
                                Task
                                    .Run(
                                        () =>
                                            SemanticModelProvider.CurrentWorkspaceFingerprint)));

        Assert
            .All(
                observed,
                value => Assert.Equal("ONE_SHOT", value));

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
    }

    [Fact]
    public void Is_Fully_Sound_Defaults_False_And_Reflects_The_Published_Value()
    {
        // Single-file / no-workspace default: NOT sound, so the unused_private_member rule
        // no-ops. Publishing a sound workspace flips it true; clearing flips it back false
        // (no leak into a later context — the AsyncLocal-clear discipline of #207 M1).
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        Assert
            .False(
                SemanticModelProvider.CurrentWorkspaceIsFullySound);

        SemanticModelProvider
            .SetActiveWorkspace(
                isFullySound: true,
                workspace: null,
                workspaceFingerprint: "fp");

        Assert
            .True(
                SemanticModelProvider.CurrentWorkspaceIsFullySound);

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);

        Assert
            .False(
                SemanticModelProvider.CurrentWorkspaceIsFullySound);
    }

    [Fact]
    public async Task Is_Fully_Sound_In_Async_Context_A_Does_Not_Affect_Context_B()
    {
        // Two concurrent contexts publish opposite soundness; each must observe its own —
        // the multi-workspace daemon must not let one request's sound workspace authorise a
        // removal in another request's degraded workspace.
        var soundReadByA
            = false;

        var soundReadByB
            = true;

        using SemaphoreSlim aHasSet
            = new(
                0,
                1);

        using SemaphoreSlim bHasSet
            = new(
                0,
                1);

        var taskA
            = Task
                .Run(
                    async () =>
                        {
                            SemanticModelProvider
                                .SetActiveWorkspace(
                                    isFullySound: true,
                                    workspace: null,
                                    workspaceFingerprint: "AAAAA");

                            aHasSet
                                .Release();

                            await bHasSet
                                .WaitAsync();

                            soundReadByA
                                = SemanticModelProvider.CurrentWorkspaceIsFullySound;
                        });

        var taskB
            = Task
                .Run(
                    async () =>
                        {
                            await aHasSet
                                .WaitAsync();

                            SemanticModelProvider
                                .SetActiveWorkspace(
                                    isFullySound: false,
                                    workspace: null,
                                    workspaceFingerprint: "BBBBB");

                            bHasSet
                                .Release();

                            soundReadByB
                                = SemanticModelProvider.CurrentWorkspaceIsFullySound;
                        });

        await Task
            .WhenAll(
                taskA,
                taskB);

        Assert
            .True(
                soundReadByA);

        Assert
            .False(
                soundReadByB);
    }

    [Fact]
    public async Task SetActiveWorkspace_In_Async_Context_A_Does_Not_Affect_Context_B()
    {
        // Two concurrent Tasks each set + read a distinct fingerprint sentinel; each
        // must observe its own value.
        var fingerprintReadByA
            = string.Empty;

        var fingerprintReadByB
            = string.Empty;

        using SemaphoreSlim aHasSet
            = new(
                0,
                1);

        using SemaphoreSlim bHasSet
            = new(
                0,
                1);

        var taskA
            = Task
                .Run(
                    async () =>
                        {
                            SemanticModelProvider
                                .SetActiveWorkspace(
                                    workspace: null,
                                    workspaceFingerprint: "AAAAA");

                            aHasSet
                                .Release();

                            await bHasSet
                                .WaitAsync();

                            fingerprintReadByA
                                = SemanticModelProvider.CurrentWorkspaceFingerprint
                                    ?? string.Empty;
                        });

        var taskB
            = Task
                .Run(
                    async () =>
                        {
                            await aHasSet
                                .WaitAsync();

                            SemanticModelProvider
                                .SetActiveWorkspace(
                                    workspace: null,
                                    workspaceFingerprint: "BBBBB");

                            bHasSet
                                .Release();

                            fingerprintReadByB
                                = SemanticModelProvider.CurrentWorkspaceFingerprint
                                    ?? string.Empty;
                        });

        await Task
            .WhenAll(
                taskA,
                taskB);

        Assert
            .Equal(
                "AAAAA",
                fingerprintReadByA);

        Assert
            .Equal(
                "BBBBB",
                fingerprintReadByB);
    }

    [Fact]
    public async Task Setting_To_Null_In_Child_Does_Not_Clear_Parent()
    {
        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: "PARENT");

        await Task
            .Run(
                () =>
                    SemanticModelProvider
                        .SetActiveWorkspace(
                            workspace: null,
                            workspaceFingerprint: null));

        // The parent context's value is unchanged by the child's clear — AsyncLocal
        // flow is one-way (parent → child) so child writes don't propagate back.
        Assert
            .Equal(
                "PARENT",
                SemanticModelProvider.CurrentWorkspaceFingerprint);

        SemanticModelProvider
            .SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
    }
}
