using Csf.Workspace.Loading;

namespace Csf.Daemon;

/// <summary>
/// What a <see cref="WorkspaceSession"/> is keyed by in the <see cref="WorkspaceSessionPool"/>:
/// the solution a run's files belong to. Two runs whose files locate the same solution
/// (<see cref="SolutionLocator.Locate"/>) share one session, whatever files they format: the
/// loaded model depends on the formatting scope only through the solution it locates.
/// </summary>
public static class WorkspaceSessionKey
{
    /// <summary>Separates the project paths of a key for a scope with no solution.</summary>
    public const char ProjectSeparator
        = ';';

    /// <summary>
    /// The key of a run over <paramref name="solutionScope"/>: the solution's path, else the
    /// project paths in ordinal order joined by <see cref="ProjectSeparator"/>; null when no
    /// project encloses the files (file-only mode, which no session serves). The project set
    /// is not part of a solution's key: the session checks it on every use, with the other
    /// inputs of its load.
    /// </summary>
    public static string? Of(
        SolutionScope solutionScope)
    {
        if (solutionScope.ProjectPaths.Count == 0)
        {
            return null;
        }

        if (solutionScope
                .SolutionPath is { } solutionPath)
        {
            return Path
                .GetFullPath(
                    solutionPath);
        }

        return string
            .Join(
                ProjectSeparator,
                solutionScope
                    .ProjectPaths
                    .Select(
                        Path.GetFullPath)
                    .Order(
                        StringComparer.Ordinal));
    }
}
