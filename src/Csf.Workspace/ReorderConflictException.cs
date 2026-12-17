namespace Csf.Workspace;

/// <summary>
/// Thrown when the reorder edits of a file's parses cannot be composed into one text
/// (<see cref="ReorderEdits.Compose"/>), or a rewrite changed code outside the lists it
/// records. The plan's gates should make this impossible; the caller disables the
/// reorder for the whole run if it fires.
/// </summary>
public sealed class ReorderConflictException
    : System.Exception
{
    public ReorderConflictException(
        string message)
        : base(
            message) { }
}
