namespace Csf.Workspace.Loading;

/// <summary>
/// How faithfully a loaded project's compilation stands in for the real build.
/// </summary>
public enum ProjectSoundness
{
    /// <summary>Parsed, restored and every reference resolved for every target framework.</summary>
    Sound,
    /// <summary>A compilation was built but at least one reference did not resolve. Its files
    /// still get a model; it carries errors, so the per-file rule vetoes protect them, but the
    /// reorder cannot trust it.</summary>
    Degraded,
    /// <summary>No compilation could be built; the project's files fall back to the BCL-only model.</summary>
    Failed,
}
