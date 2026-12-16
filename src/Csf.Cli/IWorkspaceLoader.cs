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
    /// Keeps the pre-pass result of a run over <paramref name="model"/>, so that a later run
    /// over the SAME model instance with the same <paramref name="key"/> may have it back from
    /// <see cref="KeptPrePass"/>. A loader that loads afresh keeps nothing: the next run has a
    /// new model, and the result could not be reused.
    /// </summary>
    void KeepPrePass(
        PrePassCacheKey key,
        WorkspaceModel model,
        ParameterReorderPrePass.PrePassResult result) { }

    /// <summary>
    /// The pre-pass result kept for <paramref name="key"/> over this very
    /// <paramref name="model"/> instance, or null.
    /// </summary>
    ParameterReorderPrePass.PrePassResult? KeptPrePass(
        PrePassCacheKey key,
        WorkspaceModel model)
        => null;

    /// <summary>
    /// The workspace for <paramref name="formattingScope"/>, the absolute paths of the files
    /// the run formats, as <see cref="ProjectLoader.Load(IReadOnlyList{string})"/> builds it.
    /// Never throws.
    /// </summary>
    LoadResult Load(
        IReadOnlyList<string> formattingScope);
}

/// <summary>
/// What a pre-pass result depends on besides the loaded model instance it ran over: the
/// formatting scope, in order, and the run-level reorder switches. Everything else the
/// pre-pass reads (the sources' text, the <c>.editorconfig</c> files the planner consults, the
/// environment) is an input of the model, and a change to any of them gives the next run a new
/// model instance. A result is kept only when every scope file is a source of the model, so
/// that this holds for the scope's text too.
/// </summary>
internal sealed record PrePassCacheKey(
    bool MemberReorderEnabled,
    bool ParameterReorderEnabled,
    string Scope)
{
    public static PrePassCacheKey For(
        bool memberReorderEnabled,
        bool parameterReorderEnabled,
        IReadOnlyList<string> scope)
        => new(
            memberReorderEnabled,
            parameterReorderEnabled,
            string
                .Join(
                    '\n',
                    scope));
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
