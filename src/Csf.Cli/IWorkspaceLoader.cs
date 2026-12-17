using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// Where a run gets its workspace: the loaded <see cref="LoadResult"/> for the files it
/// formats. A run in its own process loads it (<see cref="ProjectWorkspaceLoader"/>); a run
/// in the daemon takes it from a warm session. The run itself does not know which.
/// </summary>
internal interface IWorkspaceLoader
{
    /// <summary>
    /// The workspace for <paramref name="formattingScope"/>, the absolute paths of the files
    /// the run formats, as <see cref="ProjectLoader.Load(IReadOnlyList{string})"/> builds it,
    /// with the analysis cache of the session it came from, if any. Never throws.
    /// </summary>
    LoadedWorkspace Load(
        IReadOnlyList<string> formattingScope);
}

/// <summary>
/// What a run gets from its loader: the <see cref="LoadResult"/>, and the
/// <see cref="WorkspaceAnalysisCache"/> of the warm session that holds the model (null for a
/// load of the run's own, which nothing later reuses).
/// </summary>
internal sealed record LoadedWorkspace(
    WorkspaceAnalysisCache? Analyses,
    LoadResult LoadResult);

/// <summary>The loader of a run in its own process: <see cref="ProjectLoader.Load(IReadOnlyList{string})"/>.</summary>
internal sealed class ProjectWorkspaceLoader
    : IWorkspaceLoader
{
    public static readonly ProjectWorkspaceLoader Instance
        = new();

    private ProjectWorkspaceLoader() { }

    public LoadedWorkspace Load(
        IReadOnlyList<string> formattingScope)
        => new(
            null,
            ProjectLoader
                .Load(
                    formattingScope));
}
