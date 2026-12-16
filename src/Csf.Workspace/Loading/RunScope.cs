using System.Collections.Concurrent;

namespace Csf.Workspace.Loading;

/// <summary>
/// What one csf run keeps of what it reads from disk: each project's shallow parse, and the
/// file times the restore check asks for again and again. A run holds a scope for as long as it
/// lasts, and its async flow sees it; outside a scope nothing is kept. A daemon serves many runs
/// from one process, so anything kept past its run shows a later run a file as it was: a project
/// that came to reference the formatted one stayed hidden from the repository scan, and the
/// calls it makes were left passing their arguments in the old order.
/// </summary>
public sealed class RunScope
    : IDisposable
{
    private static readonly AsyncLocal<RunScope?> Current
        = new();

    private readonly RunScope? _outer;

    private RunScope(
        RunScope? outer)
        => _outer = outer;

    internal static RunScope? Active
        => Current
            .Value;

    // A file's last-write time, or null when it did not exist when first asked about.
    internal ConcurrentDictionary<string, DateTime?> LastWriteTimes { get; }
        = new(StringComparer.Ordinal);

    internal ConcurrentDictionary<string, ProjectFile> ParsedProjects { get; }
        = new(StringComparer.Ordinal);

    // The keys of what the run has already said on stderr, so a thing is said once.
    internal ConcurrentDictionary<string, byte> Said { get; }
        = new(StringComparer.Ordinal);

    /// <summary>Begins the scope of a run in this async flow; disposing it ends the scope.</summary>
    public static RunScope Begin()
    {
        RunScope scope
            = new(
                Current.Value);

        Current
            .Value
            = scope;

        return scope;
    }

    public void Dispose()
        => Current.Value = _outer;
}
