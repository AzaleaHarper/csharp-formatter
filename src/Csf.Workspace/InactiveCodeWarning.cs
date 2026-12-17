namespace Csf.Workspace;

/// <summary>
/// A reference in code that no compilation compiles which names a family the reorder changed,
/// and which csf could not bind even with that code's symbols defined: its arguments are left
/// as written, for a person to check.
/// </summary>
/// <param name="Line">One-based.</param>
public sealed record InactiveCodeWarning(
    string Path,
    int Line,
    string Message);
