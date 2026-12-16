using System.Runtime.CompilerServices;
using Csf.Daemon;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// The daemon's loader: a run's workspace comes from the <see cref="WorkspaceSessionPool"/>,
/// keyed by the solution its files belong to (<see cref="WorkspaceSessionKey"/>), loaded on
/// first use and kept fresh on every use (<see cref="WorkspaceSession.Use"/>). What the load
/// said on stderr is said again by every run that reuses the loaded workspace, as the run's
/// own load would have said it. A run with no project, and a run the pool cannot serve (the
/// daemon is stopping, or its session was removed under it), loads for itself. The same
/// resolution serves the admin verbs, so <c>csf daemon --add-workspace root</c> warms the
/// session a run over the folder uses.
/// <para>
/// It also keeps the last pre-pass result made over each model instance it handed out
/// (<see cref="KeepPrePass"/>): a run over an unchanged workspace, the same files and the
/// same switches gets it back instead of planning the reorder again, which is most of a run's
/// time when nothing changed. A load or a refresh is a new model instance, so the kept result
/// goes with the old one.
/// </para>
/// </summary>
internal sealed class PooledWorkspaceLoader(
    WorkspaceSessionPool pool)
    : IWorkspaceLoader
{
    // What each session's load wrote to stderr, to say again on a reuse; dropped with the session.
    private readonly ConditionalWeakTable<WorkspaceSession, LoadNotes>
        _loadNotes
            = new();

    // The last pre-pass result over each model instance; dropped with the model.
    private readonly ConditionalWeakTable<WorkspaceModel, PrePassEntry>
        _prePasses
            = new();

    /// <summary>
    /// Makes and loads the session a run over <paramref name="root"/> would use, as
    /// <c>csf daemon --add-workspace</c> asks; throws when no project encloses the files
    /// under it, or the load fails, and leaves no session then.
    /// </summary>
    public WorkspaceSessionInfo AddEagerly(
        string root)
    {
        var located
            = Locate(
                root)
                ?? throw new InvalidOperationException(
                    $"no project encloses the files under {root}");

        using var lease
            = pool
                .Acquire(
                    located.Key,
                    located.Files);

        WarmWorkspace warmWorkspace;

        try
        {
            warmWorkspace
                = Use(
                    located.Files,
                    located.Key,
                    lease.Session,
                    located.SolutionScope);
        }
        catch
        {
            pool
                .Remove(
                    located.Key);

            throw;
        }

        return new WorkspaceSessionInfo(
            LastAcquiredAt: null,
            LeaseCount: 0,
            LoadedAt: warmWorkspace
                .Snapshot
                .LoadedAt
                .ToString(
                    "o"),
            MarkedForEviction: false,
            TrackedFileCount: warmWorkspace
                .Snapshot
                .TrackedFileCount,
            WorkspaceRoot: located.Key);
    }

    /// <inheritdoc/>
    public void KeepPrePass(
        PrePassCacheKey key,
        WorkspaceModel model,
        ParameterReorderPrePass.PrePassResult result)
        => _prePasses
            .AddOrUpdate(
                model,
                new PrePassEntry(
                    key,
                    result));

    /// <inheritdoc/>
    public ParameterReorderPrePass.PrePassResult? KeptPrePass(
        PrePassCacheKey key,
        WorkspaceModel model)
    {
        if (!_prePasses
                .TryGetValue(
                    model,
                    out var prePassEntry)
            || prePassEntry.Key != key)
        {
            return null;
        }

        RunConsole
            .DaemonError
            .WriteLine(
                "csf daemon: pre-pass reused");

        return prePassEntry
            .Result;
    }

    /// <inheritdoc/>
    public LoadResult Load(
        IReadOnlyList<string> formattingScope)
    {
        SolutionScope solutionScope;

        try
        {
            solutionScope
                = SolutionLocator
                    .Locate(
                        formattingScope);
        }
        catch (Exception exception)
        when (ProjectLoader.IsLoadFailure(exception))
        {
            // The loader locates again, fails the same way, and says so.
            return ProjectLoader
                .Load(
                    formattingScope);
        }

        if (WorkspaceSessionKey
                .Of(
                    solutionScope) is not { } key)
        {
            // No project encloses the files: file-only mode, as the loader would answer.
            return LoadResult.FileOnly;
        }

        try
        {
            using var lease
                = pool
                    .Acquire(
                        key,
                        formattingScope);

            return Use(
                formattingScope,
                key,
                lease.Session,
                solutionScope)
                .LoadResult;
        }
        catch (ObjectDisposedException)
        {
            return ProjectLoader
                .Load(
                    formattingScope,
                    solutionScope);
        }
    }

    // Takes the workspace from the session, loading it through the located loader when the
    // session must, with the load's stderr recorded; says a kept record again on a reuse; and
    // tells the daemon's own log what happened.
    private WarmWorkspace Use(
        IReadOnlyList<string> formattingScope,
        string key,
        WorkspaceSession session,
        SolutionScope solutionScope)
    {
        string? saidByTheLoad
            = null;

        var warmWorkspace
            = session
                .Use(
                    formattingScope,
                    scope =>
                        {
                            using var recording
                                = RunConsole.RecordError();

                            var loadResult
                                = ProjectLoader
                                    .Load(
                                        scope,
                                        solutionScope);

                            saidByTheLoad
                                = recording
                                    .Text;

                            return loadResult;
                        },
                    solutionScope);

        if (saidByTheLoad is not null)
        {
            _loadNotes
                .AddOrUpdate(
                    session,
                    new LoadNotes(
                        saidByTheLoad));
        }
        else if (_loadNotes
                .TryGetValue(
                    session,
                    out var loadNotes)
            && loadNotes.Text.Length > 0)
        {
            Console
                .Error
                .Write(
                    loadNotes.Text);
        }

        RunConsole
            .DaemonError
            .WriteLine(
                Describe(
                    key,
                    warmWorkspace));

        return warmWorkspace;
    }

    // One line for the daemon's log per use of a session: what the run got and why.
    private static string Describe(
        string key,
        WarmWorkspace warmWorkspace)
    {
        var what
            = warmWorkspace
                .Use switch
            {
                WorkspaceUse.Loaded => $"loaded ({warmWorkspace.Reason})",
                WorkspaceUse.Refreshed =>
                    $"refreshed {warmWorkspace.RefreshedFileCount} file(s)",
                _ => "reused",
            };

        return $"csf daemon: workspace={key} {what} version={warmWorkspace
            .Snapshot
            .Version} files={warmWorkspace
            .Snapshot
            .TrackedFileCount}";
    }

    /// <summary>
    /// Reserves the session a run over <paramref name="root"/> would use, to load on its first
    /// use (<c>csf daemon --workspace root</c>); the key, or null when no project encloses the
    /// files under the folder.
    /// </summary>
    public string? Reserve(
        string root)
    {
        if (Locate(
                root) is not { } located)
        {
            return null;
        }

        using var lease
            = pool
                .Acquire(
                    located.Key,
                    located.Files);

        return located
            .Key;
    }

    /// <summary>
    /// The key an admin verb names: a key the pool holds, as given; else the key of a run over
    /// the folder; else the text as given (the pool then has nothing by it).
    /// </summary>
    public string ResolveKey(
        string keyOrRoot)
    {
        if (pool.Contains(keyOrRoot))
        {
            return keyOrRoot;
        }

        if (!Directory
            .Exists(
                keyOrRoot))
        {
            return keyOrRoot;
        }

        return Locate(
            keyOrRoot)
            ?.Key
            ?? keyOrRoot;
    }

    // The files a run over the folder formats, their solution and its key; null without a project.
    private static Located? Locate(
        string root)
    {
        var files
            = FileDiscovery
                .Discover(
                    [
                        root
                    ],
                    warning =>
                        Console
                            .Error
                            .WriteLine(
                                warning))
                .Select(
                    Path.GetFullPath)
                .ToList();

        var solutionScope
            = SolutionLocator
                .Locate(
                    files);

        return WorkspaceSessionKey
            .Of(
                solutionScope) is { } key
            ? new Located(
                files,
                key,
                solutionScope)
            : null;
    }

    private sealed record LoadNotes(
        string Text);

    private sealed record Located(
        List<string> Files,
        string Key,
        SolutionScope SolutionScope);

    private sealed record PrePassEntry(
        PrePassCacheKey Key,
        ParameterReorderPrePass.PrePassResult Result);
}
