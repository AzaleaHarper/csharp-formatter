namespace Csf.Domain;

/// <summary>
/// Determines how a <see cref="DocLine"/> behaves when its enclosing group is rendered flat.
/// </summary>
public enum LineMode
{
    /// <summary>Becomes a single space when flat; a newline when broken.</summary>
    Soft,

    /// <summary>Always becomes a newline, regardless of group state.</summary>
    Hard,

    /// <summary>Becomes nothing (zero chars) when flat; a newline when broken.</summary>
    SoftLine,
}
