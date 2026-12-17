using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// xUnit collection for tests touching <see cref="SemanticModelProvider"/>'s active-workspace
/// state. That state is per ExecutionContext (AsyncLocal), so the collection is not needed for
/// correctness; new tests should not join it unless they need serial execution for another reason.
/// </summary>
// CA1711 flags the "Collection" suffix, which xUnit's [CollectionDefinition] convention requires.
#pragma warning disable CA1711
[CollectionDefinition(
    "ActiveWorkspace",
    DisableParallelization = true)]
public sealed class ActiveWorkspaceCollection;
#pragma warning restore CA1711
