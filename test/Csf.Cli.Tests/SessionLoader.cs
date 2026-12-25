using Csf.Daemon;
using Csf.Workspace.Loading;

namespace Csf.Cli.Tests;

/// <summary>
/// The daemon's loader in miniature: the run's workspace comes from a warm
/// <see cref="WorkspaceSession"/>, so the run goes the way a daemon's does, each file through
/// the clean-file gate.
/// </summary>
internal sealed class SessionLoader(
    WorkspaceSession session)
    : IWorkspaceLoader
{
    public WarmWorkspace? Last { get; private set; }

    public LoadedWorkspace Load(
        IReadOnlyList<string> formattingScope)
    {
        var solutionScope
            = SolutionLocator.Locate(formattingScope);

        Last
            = session.Use(
                formattingScope,
                scope => ProjectLoader.Load(
                    scope,
                    solutionScope),
                solutionScope);

        return new LoadedWorkspace(
            Last.Analyses,
            Last.LoadResult);
    }
}
