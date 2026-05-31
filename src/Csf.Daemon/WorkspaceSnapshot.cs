// src/Csf.Daemon/WorkspaceSnapshot.cs
using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Daemon;

/// <summary>
/// Immutable, point-in-time capture of a <see cref="WorkspaceSession"/>'s loaded state.
/// Returned by <see cref="WorkspaceSession.Snapshot"/>. All fields come from a single
/// <c>SessionState</c> captured atomically under the session's lock — readers carry the
/// snapshot through the entire format request without holding any lock. <see cref="WorkspaceModel"/>
/// is null in file-only mode (no project loaded). <see cref="CsfConfigResolver"/> is never null:
/// the workspace-root scope resolver is always populated at load time so the snapshot is
/// self-contained.
/// </summary>
public sealed record WorkspaceSnapshot(
    CsfConfigResolver CsfConfigResolver,
    DateTimeOffset LoadedAt,
    int TrackedFileCount,
    string? WorkspaceFingerprint,
    WorkspaceModel? WorkspaceModel);
