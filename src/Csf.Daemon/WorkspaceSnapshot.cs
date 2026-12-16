using Csf.Workspace.Loading;

namespace Csf.Daemon;

/// <summary>
/// Immutable, point-in-time capture of a <see cref="WorkspaceSession"/>'s loaded state, taken
/// under the session's lock. <see cref="WorkspaceModel"/> is null in file-only mode (no project
/// loaded). <see cref="TrackedFileCount"/> counts the project inputs and sources the session
/// compares on each use; <see cref="Version"/> advances on every load and refresh.
/// </summary>
public sealed record WorkspaceSnapshot(
    DateTimeOffset LoadedAt,
    int TrackedFileCount,
    long Version,
    WorkspaceModel? WorkspaceModel);
