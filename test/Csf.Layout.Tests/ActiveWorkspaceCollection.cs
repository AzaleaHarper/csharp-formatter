using Xunit;

namespace Csf.Layout.Tests;

/// <summary>
/// Serializes every <see cref="Csf.Layout.Tests"/> test class annotated
/// <c>[Collection("ActiveWorkspace")]</c> so no two such tests run in parallel.
/// Required because <see cref="Csf.Workspace.SemanticModelProvider.SetActiveWorkspace"/>
/// writes PROCESS-GLOBAL static state — a test that publishes a workspace must not
/// overlap with any other test that reads the global state (otherwise it may
/// receive the wrong semantic model or fingerprint).
/// <para>
/// Mirrors <c>Csf.Cli.Tests.ActiveWorkspaceCollection</c> /
/// <c>Csf.Workspace.Tests.Loading.ActiveWorkspaceCollection</c>. The collection name is
/// shared by convention across assemblies — xUnit's <c>[CollectionDefinition]</c>
/// serializes within an assembly, not across assemblies, so each test project needs its
/// own definition.
/// </para>
/// </summary>
// CA1711 flags the "Collection" suffix, but xUnit's [CollectionDefinition]
// convention requires exactly that suffix — the class name IS the collection
// name token.
#pragma warning disable CA1711
[CollectionDefinition(
    "ActiveWorkspace",
    DisableParallelization = true)]
public sealed class ActiveWorkspaceCollection;
#pragma warning restore CA1711
