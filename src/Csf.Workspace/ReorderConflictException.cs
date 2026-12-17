namespace Csf.Workspace;

/// <summary>
/// Thrown when reorder edits unioned from two TFM parses of the same file overlap
/// with different replacement text. The intersection rule (a kept family has the same
/// permutation in every TFM) should make this impossible; the caller disables the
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
