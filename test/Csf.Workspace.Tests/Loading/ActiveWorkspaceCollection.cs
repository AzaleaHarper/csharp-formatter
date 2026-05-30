using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// xUnit collection that serializes tests touching <see cref="SemanticModelProvider"/>'s
/// active-workspace state. After the AsyncLocal refactor (gitea #207 M1) the
/// state is per-ExecutionContext rather than process-global, so this serialization
/// is now redundant for correctness — tests in the collection no longer interfere
/// with each other regardless of parallelism. Kept for historical continuity;
/// removing it is a follow-up cleanup. New tests should NOT join this collection
/// unless they specifically need serialized execution for unrelated reasons.
/// </summary>
// CA1711 flags the "Collection" suffix, but xUnit's [CollectionDefinition] convention
// requires exactly that suffix — the class name IS the collection name token.
#pragma warning disable CA1711
[CollectionDefinition(
    "ActiveWorkspace",
    DisableParallelization = true)]
public sealed class ActiveWorkspaceCollection;
#pragma warning restore CA1711
