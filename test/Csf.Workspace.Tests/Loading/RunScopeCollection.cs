using Xunit;

namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// The tests that begin a <see cref="Workspace.Loading.RunScope"/>, or go by what one reads
/// when it begins (the diagnostics switches, the counts the diagnostics report), run one at a
/// time: beginning a run reads the process's environment and starts the process-wide counts
/// over, which a test in another class would see halfway through.
/// </summary>
// CA1711 flags the "Collection" suffix, but xUnit's [CollectionDefinition] convention
// requires exactly that suffix — the class name IS the collection name token.
#pragma warning disable CA1711
[CollectionDefinition(
    "RunScope",
    DisableParallelization = true)]
public sealed class RunScopeCollection;
#pragma warning restore CA1711
