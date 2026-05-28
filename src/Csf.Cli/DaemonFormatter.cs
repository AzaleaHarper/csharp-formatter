using Csf.Daemon;
using Csf.Domain;
using Csf.Workspace;

namespace Csf.Cli;

/// <summary>
/// Builds the format delegate the <see cref="Csf.Daemon.DaemonServer"/> calls per
/// request. Phase 1 provides a stateless delegate (fresh workspace load per call).
/// Phase 2 provides a warm-session delegate that amortizes the workspace load.
/// </summary>
public static class DaemonFormatter
{
    /// <summary>
    /// Returns a stateless format delegate suitable for use with
    /// <see cref="DaemonServer"/>: builds a fresh <see cref="CsfConfigResolver"/>
    /// and <see cref="FormatRunner"/> on every call.
    /// </summary>
    public static Func<string, bool, CancellationToken, Task<DaemonFormatResult>> Stateless()
        => FormatFileStatelessAsync;

    /// <summary>
    /// Returns a warm format delegate backed by <paramref name="session"/>. The
    /// session holds the workspace across requests and reloads only when
    /// .editorconfig or project files change (mtime-based invalidation).
    /// This is the Phase 2 format delegate — it amortizes the workspace load cost.
    /// </summary>
    public static Func<string, bool, CancellationToken, Task<DaemonFormatResult>> Warm(
        WorkspaceSession workspaceSession)
        => (absolutePath, checkOnly, cancellationToken)
            => FormatFileWarmAsync(
                absolutePath,
                checkOnly,
                workspaceSession,
                cancellationToken);

    private static async Task<DaemonFormatResult> FormatFileStatelessAsync(
        string absolutePath,
        bool checkOnly,
        CancellationToken cancellationToken)
    {
        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    absolutePath
                ]);

        var csfOptions
            = csfConfigResolver
                .For(
                    absolutePath);

        FormatRunner formatRunner
            = new(
                memberReorderEnabled: csfOptions
                    .ReorderMembers,
                resolver: csfConfigResolver);

        var formatResult
            = await formatRunner
                .FormatAsync(
                    cancellationToken: cancellationToken,
                    captureText: true,
                    checkOnly: checkOnly,
                    path: absolutePath,
                    useWorkspace: true);

        return ToFormatResult(
            formatResult,
            csfOptions.Whitespace);
    }

    private static async Task<DaemonFormatResult> FormatFileWarmAsync(
        string absolutePath,
        bool checkOnly,
        WorkspaceSession workspaceSession,
        CancellationToken cancellationToken)
    {
        // Validate/refresh the session for this request. This is a mtime check
        // on tracked .editorconfig and .csproj files — cheap when nothing changed,
        // a full reload when any tracked file has been modified.
        workspaceSession.EnsureFresh();

        var csfConfigResolver
            = workspaceSession.CsfConfigResolver
            ?? CsfConfigResolver.ForScope(
                [absolutePath]);

        var csfOptions
            = csfConfigResolver
                .For(
                    absolutePath);

        // Publish the warm workspace so SemanticModelProvider.ForSingleTree
        // uses project-scoped compilations (with project references, NuGet packages,
        // and framework refs) instead of the BCL-only fallback. We set and clear
        // around the format call so stale state is not left behind between requests.
        // Phase 4 will introduce a reader/writer lock for concurrent access.
        var workspaceFingerprint
            = workspaceSession.WorkspaceModel is null
                ? null
                : WorkspaceFingerprint.Compute(
                    workspaceSession
                        .WorkspaceModel
                        .AllFileEntries());

        SemanticModelProvider.SetActiveWorkspace(
            workspaceSession.WorkspaceModel,
            workspaceFingerprint);

        try
        {
            FormatRunner formatRunner
                = new(
                    memberReorderEnabled: csfOptions
                        .ReorderMembers,
                    resolver: csfConfigResolver);

            var formatResult
                = await formatRunner
                    .FormatAsync(
                        cancellationToken: cancellationToken,
                        captureText: true,
                        checkOnly: checkOnly,
                        path: absolutePath,
                        useWorkspace: workspaceSession.WorkspaceModel is not null);

            return ToFormatResult(
                formatResult,
                csfOptions.Whitespace);
        }
        finally
        {
            SemanticModelProvider.SetActiveWorkspace(
                workspace: null,
                workspaceFingerprint: null);
        }
    }

    private static DaemonFormatResult ToFormatResult(
        FormatResult formatResult,
        WhitespaceOptions whitespace)
        => formatResult.Status switch
        {
            FormatStatus.Changed => FormatSuccess(
                DaemonFormatStatus.Changed,
                formatResult
                    .FormattedText,
                whitespace),
            FormatStatus.NoChange => FormatSuccess(
                DaemonFormatStatus.NoChange,
                formatResult
                    .FormattedText,
                whitespace),
            _ => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: formatResult
                    .ErrorMessage,
                FormattedText: null,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.Errored,
                Utf8Bom: null),
        };

    private static DaemonFormatResult FormatSuccess(
        DaemonFormatStatus daemonFormatStatus,
        string? formattedText,
        WhitespaceOptions whitespace)
        => new(
            EndOfLine: whitespace.LineEnding == LineEnding.Crlf
                ? "crlf"
                : null,
            ErrorMessage: null,
            FormattedText: formattedText,
            InsertFinalNewline: whitespace
                .InsertFinalNewline
                ? null
                : false,
            Status: daemonFormatStatus,
            Utf8Bom: whitespace
                .Utf8Bom
                ? true
                : null);
}
