using Xunit;

namespace Csf.Daemon.Tests;

/// <summary>
/// The tests that change the process's environment run one at a time, after every parallel
/// collection: a <see cref="WorkspaceSession"/> compares the environment on each use and
/// loads again when it differs, so a variable set by one test class mid-flight reads as a
/// change to every session another class is using.
/// </summary>
// CA1711 flags the "Collection" suffix, but xUnit's [CollectionDefinition] convention
// requires exactly that suffix — the class name IS the collection name token.
#pragma warning disable CA1711
[CollectionDefinition(
    "ProcessEnvironment",
    DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection;
#pragma warning restore CA1711
