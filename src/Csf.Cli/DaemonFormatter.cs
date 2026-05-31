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
    /// and <see cref="FormatRunner"/> on every call. The <c>workspaceHint</c> parameter
    /// is ignored — the stateless path does not consult any warm session.
    /// </summary>
    public static Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> Stateless()
        => FormatFileStatelessAsync;

    /// <summary>
    /// Returns a warm format delegate backed by <paramref name="workspaceSession"/>.
    /// The session holds the workspace across requests and reloads only when
    /// .editorconfig or project files change (mtime-based invalidation).
    /// This is the Phase 2 format delegate — it amortizes the workspace load cost.
    /// The <c>workspaceHint</c> parameter is ignored — this delegate is bound to a
    /// single session; multi-workspace routing is handled by the Phase 3 delegate.
    /// </summary>
    public static Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> Warm(
        WorkspaceSession workspaceSession)
        => (absolutePath, checkOnly, workspaceHint, cancellationToken)
            => FormatFileWarmAsync(
                absolutePath,
                checkOnly,
                workspaceSession,
                cancellationToken);

    /// <summary>
    /// Returns a verify-mode wrapped format delegate. On each request, runs
    /// the warm path; samples per <paramref name="verifyRate"/> and on a
    /// sampled request also runs a fresh cacheless format, comparing
    /// <c>(FormattedText, Status)</c>. On mismatch: logs to stderr + the
    /// <paramref name="verifyLog"/>, calls <see cref="WorkspaceSession.Invalidate"/>
    /// on <paramref name="workspaceSession"/>, and returns the fresh result
    /// (correctness wins). On agreement or non-sample: returns the warm
    /// result. See spec §1 / §3.
    /// </summary>
    public static Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> WarmWithVerify(
        VerifyLog verifyLog,
        double verifyRate,
        VerifyStats verifyStats,
        WorkspaceSession workspaceSession)
        => WarmWithVerifyCore(
            freshDelegate: FormatFileStatelessAsync,
            invalidate: workspaceSession.Invalidate,
            verifyLog: verifyLog,
            verifyRate: verifyRate,
            verifyStats: verifyStats,
            warmDelegate: Warm(
                workspaceSession));

    /// <summary>
    /// Testable core of <see cref="WarmWithVerify"/>: takes the warm and
    /// fresh delegates and an invalidate action as parameters so unit tests
    /// can substitute stubs without standing up a real
    /// <see cref="WorkspaceSession"/> or workspace.
    /// </summary>
    internal static Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> WarmWithVerifyCore(
        Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> freshDelegate,
        Action invalidate,
        VerifyLog verifyLog,
        double verifyRate,
        VerifyStats verifyStats,
        Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> warmDelegate)
        => async (absolutePath, checkOnly, workspaceHint, cancellationToken) =>
        {
            var warmResult
                = await warmDelegate(
                    absolutePath,
                    checkOnly,
                    workspaceHint,
                    cancellationToken);

            if (Random.Shared.NextDouble() >= verifyRate)
            {
                return warmResult;
            }

            verifyStats
                .RecordSample();

            DaemonFormatResult freshResult;

            try
            {
                freshResult
                    = await freshDelegate(
                        absolutePath,
                        checkOnly,
                        workspaceHint,
                        cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                await Console
                    .Error
                    .WriteLineAsync(
                        $"csf daemon verify-mode fresh-path failed: {exception
                            .Message}");

                return warmResult;
            }

            if (ResultsAgree(
                warmResult,
                freshResult))
            {
                return warmResult;
            }

            verifyStats
                .RecordMismatch();

            await LogMismatchAsync(
                absolutePath,
                freshResult,
                verifyLog,
                warmResult,
                cancellationToken);

            invalidate();

            return freshResult;
        };

    /// <summary>
    /// Multi-workspace warm factory. Returns a format delegate that, per request,
    /// resolves the workspace root (via the request's <c>workspaceHint</c> or
    /// <see cref="Csf.Daemon.WorkspaceResolver.WalkUp"/>), gets-or-creates the
    /// corresponding <see cref="Csf.Daemon.WorkspaceSession"/> from
    /// <paramref name="pool"/>, and formats. Null workspace root → file-only mode
    /// (no session). Used by the multi-workspace daemon (#207 M1).
    /// </summary>
    public static Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> MultiWorkspaceWarm(
        Csf.Daemon.WorkspaceSessionPool pool)
        => (absolutePath, checkOnly, workspaceHint, cancellationToken)
            => MultiWorkspaceFormatAsync(
                absolutePath,
                checkOnly,
                pool,
                workspaceHint,
                cancellationToken);

    /// <summary>
    /// Multi-workspace warm factory with verify-mode wrapper. Same workspace
    /// resolution as <see cref="MultiWorkspaceWarm"/>, plus the sampled
    /// double-format compare from #204. On a mismatch the invalidate action
    /// targets only the specific session involved (per-workspace
    /// <see cref="Csf.Daemon.WorkspaceSession.Invalidate"/>), not the whole pool.
    /// </summary>
    public static Func<string, bool, string?, CancellationToken, Task<DaemonFormatResult>> MultiWorkspaceWarmWithVerify(
        Csf.Daemon.WorkspaceSessionPool pool,
        VerifyLog verifyLog,
        double verifyRate,
        VerifyStats verifyStats)
        => async (absolutePath, checkOnly, workspaceHint, cancellationToken) =>
        {
            // Resolve once; route the verify wrapper through the per-request
            // session so the invalidate action targets ONLY this workspace.
            var workspaceRoot
                = workspaceHint ?? Csf.Daemon.WorkspaceResolver.WalkUp(absolutePath);

            if (workspaceRoot is null)
            {
                var statelessWrapper
                    = WarmWithVerifyCore(
                        freshDelegate: FormatFileStatelessAsync,
                        invalidate: () => { },
                        verifyLog: verifyLog,
                        verifyRate: verifyRate,
                        verifyStats: verifyStats,
                        warmDelegate: Stateless());

                return await statelessWrapper(
                    absolutePath,
                    checkOnly,
                    workspaceHint,
                    cancellationToken);
            }

            // Hold the lease across warm + verify so eviction (later in M2) cannot
            // dispose the underlying session mid-double-format.
            using var lease
                = pool
                    .Acquire(
                        workspaceRoot);

            var wrapper
                = WarmWithVerifyCore(
                    freshDelegate: FormatFileStatelessAsync,
                    invalidate: lease
                        .Session
                        .Invalidate,
                    verifyLog: verifyLog,
                    verifyRate: verifyRate,
                    verifyStats: verifyStats,
                    warmDelegate: Warm(
                        lease
                            .Session));

            return await wrapper(
                absolutePath,
                checkOnly,
                workspaceHint,
                cancellationToken);
        };

    private static async Task<DaemonFormatResult> MultiWorkspaceFormatAsync(
        string absolutePath,
        bool checkOnly,
        Csf.Daemon.WorkspaceSessionPool pool,
        string? workspaceHint,
        CancellationToken cancellationToken)
    {
        var workspaceRoot
            = workspaceHint ?? Csf.Daemon.WorkspaceResolver.WalkUp(absolutePath);

        if (workspaceRoot is null)
        {
            return await FormatFileStatelessAsync(
                absolutePath,
                checkOnly,
                workspaceHint: null,
                cancellationToken);
        }

        using var lease
            = pool
                .Acquire(
                    workspaceRoot);

        return await FormatFileWarmAsync(
            absolutePath,
            checkOnly,
            lease
                .Session,
            cancellationToken);
    }

    private static bool ResultsAgree(
        DaemonFormatResult left,
        DaemonFormatResult right)
        => string.Equals(left.FormattedText, right.FormattedText, StringComparison.Ordinal)
            && left.Status == right.Status;

    private static int FirstDiffOffset(
        string? left,
        string? right)
    {
        // -1 sentinel: at least one input was null (e.g. an errored result with no
        // FormattedText). Distinguishes from "diff at char 0" which is a valid value
        // for two non-null strings that differ from the first character.
        if (left is null
            || right is null)
        {
            return -1;
        }

        var commonLength
            = Math.Min(
                left.Length,
                right.Length);

        for (
            var i = 0;
            i < commonLength;
            i++)
        {
            if (left[i] != right[i])
            {
                return i;
            }
        }

        return commonLength;
    }

    private static async Task LogMismatchAsync(
        string absolutePath,
        DaemonFormatResult freshResult,
        VerifyLog verifyLog,
        DaemonFormatResult warmResult,
        CancellationToken cancellationToken)
    {
        var warmTextLength
            = warmResult
                .FormattedText
                ?.Length ?? 0;

        var freshTextLength
            = freshResult
                .FormattedText
                ?.Length ?? 0;

        var firstDiffOffset
            = FirstDiffOffset(
                warmResult
                    .FormattedText,
                freshResult
                    .FormattedText);

        await Console
            .Error
            .WriteLineAsync(
                $"csf daemon verify-mismatch: path={absolutePath} warm-chars={warmTextLength} fresh-chars={freshTextLength} first-diff-offset={firstDiffOffset} warm-status={warmResult
                    .Status} fresh-status={freshResult
                    .Status} reloading-session");

        VerifyMismatchEntry entry
            = new(
                FilePath: absolutePath,
                FirstDiffOffset: firstDiffOffset,
                FreshStatus: freshResult
                    .Status
                    .ToString()
                    .ToLowerInvariant(),
                FreshTextLength: freshTextLength,
                TimestampUtc: DateTime
                    .UtcNow
                    .ToString("o"),
                WarmStatus: warmResult
                    .Status
                    .ToString()
                    .ToLowerInvariant(),
                WarmTextLength: warmTextLength);

        await verifyLog
            .WriteAsync(
                entry,
                cancellationToken);
    }

    private static async Task<DaemonFormatResult> FormatFileStatelessAsync(
        string absolutePath,
        bool checkOnly,
        string? workspaceHint,
        CancellationToken cancellationToken)
    {
        // workspaceHint ignored — the stateless path is also the verify-mode fresh
        // delegate and intentionally does not consult any workspace. The parameter
        // is present only to match the daemon's extended format-delegate signature.
        _ = workspaceHint;

        var csfConfigResolver
            = CsfConfigResolver.ForScope(
                [
                    absolutePath
                ]);

        var csfOptions
            = csfConfigResolver
                .For(
                    absolutePath);

        // No cache: this method is also used as the verify-mode fresh delegate
        // (DaemonFormatter.WarmWithVerify → WarmWithVerifyCore freshDelegate). Adding
        // a FormatCache here would let a cached entry satisfy the fresh side of the
        // verify comparison, silently disarming mismatch detection. Keep cache = null
        // unconditionally. See spec §1 cache discipline.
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
        //
        // Both WorkspaceModel and WorkspaceFingerprint are read from the warm session
        // — WorkspaceFingerprint is computed ONCE at LoadSession time and cached on
        // SessionState, not recomputed per request (#185).
        SemanticModelProvider.SetActiveWorkspace(
            workspaceSession.WorkspaceModel,
            workspaceSession.WorkspaceFingerprint);

        try
        {
            FormatRunner formatRunner
                = new(
                    memberReorderEnabled: csfOptions
                        .ReorderMembers,
                    resolver: csfConfigResolver);

            // useWorkspace stays true even when no project loaded: the one-shot CLI
            // (Program.cs) runs semantic rewriters with the BCL-only
            // SemanticModelProvider fallback in that case, and the daemon must match it
            // byte-identically (csf-daemon spec §1 non-negotiable invariant).
            // SemanticModelProvider.ForSingleTree handles the no-workspace case by
            // falling back to the shared BCL compilation — the same code path the
            // one-shot CLI hits. `--no-workspace` is parsed by the shared CLI arg loop
            // (CommandLine.cs) but RunDaemonServerAsync never reads
            // commandLineOptions.UseWorkspace — the daemon's warm path always runs with
            // workspace enabled regardless of CLI args, so an unconditional `true` here
            // is correct. Each semantic rewriter has its own safety floor that makes
            // BCL fallback sound (see warm/fresh divergence design spec §1.1, gitea #203).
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
