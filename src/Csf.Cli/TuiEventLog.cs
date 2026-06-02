namespace Csf.Cli;

/// <summary>
/// Bounded ring buffer of TUI event entries (last <see cref="Capacity"/>).
/// Thread safety: callers must serialize <see cref="Add"/> and <see cref="Snapshot"/>
/// externally (via <see cref="TuiState"/>'s lock).
/// </summary>
internal sealed class TuiEventLog
{
    public const int Capacity
        = 10;

    private readonly Queue<TuiEventEntry> _entries
        = new(
            Capacity);

    public void Add(
        TuiEventEntry entry)
    {
        if (_entries.Count == Capacity)
        {
            _entries
                .Dequeue();
        }

        _entries
            .Enqueue(
                entry);
    }

    public IReadOnlyList<TuiEventEntry> Snapshot()
        => _entries
            .ToList();
}

internal sealed record TuiEventEntry(
    string Op,
    string Status,
    string Summary,
    DateTimeOffset Timestamp);
