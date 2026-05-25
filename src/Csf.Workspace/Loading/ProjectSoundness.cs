namespace Csf.Workspace.Loading;

/// <summary>
/// How faithfully a loaded project's compilation stands in for the real build.
/// </summary>
public enum ProjectSoundness
{
    /// <summary>Parsed + restored + every reference resolved for every target framework.</summary>
    Sound,
    /// <summary>A compilation was built, but at least one reference did not resolve (a
    /// referenced project failed/was absent, a package/ref-pack DLL was missing, or a
    /// dependency-cycle back-edge was dropped). Files still get a model; it carries errors,
    /// so per-file rule vetoes protect them. NOT reorder-trustworthy.</summary>
    Degraded,
    /// <summary>No compilation could be built (.csproj parse error, project file missing,
    /// restore produced no assets). The project's files fall back to the BCL-only model.</summary>
    Failed,
}
