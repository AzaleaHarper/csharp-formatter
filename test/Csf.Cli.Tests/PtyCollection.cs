using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Serializes the PTY-driven TUI integration tests: spawning real daemon and
/// <c>script(1)</c> processes concurrently is fragile.
/// </summary>
[CollectionDefinition("Pty")]
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "xUnit collection-definition naming convention.")]
public sealed class PtyCollection { }
