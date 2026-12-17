using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Serializes the <c>[Collection("ActiveWorkspace")]</c> test classes:
/// <see cref="Csf.Workspace.SemanticModelProvider.SetActiveWorkspace"/> writes process-global state, so a
/// test that publishes a workspace must not overlap one that reads it. xUnit serializes a collection within
/// one assembly only, so each test project needs its own definition.
/// </summary>
// CA1711 flags the "Collection" suffix, which xUnit's naming convention requires.
#pragma warning disable CA1711
[CollectionDefinition(
    "ActiveWorkspace",
    DisableParallelization = true)]
public sealed class ActiveWorkspaceCollection;
#pragma warning restore CA1711
