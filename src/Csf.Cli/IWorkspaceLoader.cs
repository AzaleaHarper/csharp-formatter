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
    /// the run formats, as <see cref="ProjectLoader.Load(IReadOnlyList{string})"/> builds it.
    /// Never throws.
    /// </summary>
    LoadResult Load(
        IReadOnlyList<string> formattingScope);
}

/// <summary>The loader of a run in its own process: <see cref="ProjectLoader.Load(IReadOnlyList{string})"/>.</summary>
internal sealed class ProjectWorkspaceLoader
    : IWorkspaceLoader
{
    public static readonly ProjectWorkspaceLoader Instance
        = new();

    private ProjectWorkspaceLoader() { }

    public LoadResult Load(
        IReadOnlyList<string> formattingScope)
        => ProjectLoader
            .Load(
                formattingScope);
}
