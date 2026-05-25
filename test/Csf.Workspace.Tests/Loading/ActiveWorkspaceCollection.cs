using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// Serializes every test class annotated <c>[Collection("ActiveWorkspace")]</c> so no two
/// such tests run in parallel. Required because <see cref="SemanticModelProvider.SetActiveWorkspace"/>
/// writes PROCESS-GLOBAL static state: a test that publishes a workspace must not overlap with
/// any other test that calls <see cref="SemanticModelProvider.ForSingleTree(Microsoft.CodeAnalysis.SyntaxTree)"/> —
/// the bare overload that reads the global state — or it may receive the wrong semantic model.
/// </summary>
// CA1711 flags the "Collection" suffix, but xUnit's [CollectionDefinition] convention
// requires exactly that suffix — the class name IS the collection name token.
#pragma warning disable CA1711
[CollectionDefinition(
    "ActiveWorkspace",
    DisableParallelization = true)]
public sealed class ActiveWorkspaceCollection;
#pragma warning restore CA1711
