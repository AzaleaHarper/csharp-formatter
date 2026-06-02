using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Serializes the PTY-driven TUI integration tests. They share a per-test
/// XDG_RUNTIME_DIR but spawning real daemon + script(1) processes
/// concurrently is fragile, so we run them sequentially.
/// </summary>
[CollectionDefinition(
    "Pty")]
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "xUnit collection-definition naming convention.")]
public sealed class PtyCollection { }
