using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Runs <see cref="DaemonParityTests"/> one at a time: each test starts csf processes and a
/// daemon, and running them side by side would only make their timing noisier.
/// </summary>
// CA1711 flags the "Collection" suffix, which the other collection definitions here use too.
#pragma warning disable CA1711
[CollectionDefinition(
    "DaemonParity",
    DisableParallelization = true)]
public sealed class DaemonParityCollection;
#pragma warning restore CA1711
