using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// The per-file front of a run that has a warm session's <see cref="CleanFileMemo"/>: a file
/// the memo knows clean under every input its format would read (its bytes, its resolved
/// settings, the compilation instances it is bound in, the build) is not formatted again;
/// its result is the clean result, with the warnings that run said. Every other file is
/// formatted, and recorded when it comes out clean and the memo can cover it
/// (<see cref="CleanFileMemo.Covers"/>). A file the pre-pass rewrote goes straight to the
/// formatter: it is changed by construction. A run with no memo (its own process, or no
/// workspace) formats every file, as it always did.
/// </summary>
internal sealed class CleanFileGate(
    Guid buildIdentity,
    IReadOnlySet<string>? deadCandidateFiles,
    bool memberReorderEnabled,
    CleanFileMemo memo,
    CsfConfigResolver resolver,
    WorkspaceModel workspaceModel)
{
    private int _recordedCount;

    private int _skippedCount;

    /// <summary>
    /// The gate of a run whose pre-pass gave <paramref name="prePassResult"/>: null when the
    /// workspace did not come from a warm session, or no model loaded.
    /// </summary>
    public static CleanFileGate? For(
        bool memberReorderEnabled,
        ParameterReorderPrePass.PrePassResult prePassResult,
        CsfConfigResolver resolver)
    {
        if (prePassResult
            .Analyses is not { } analyses
            || prePassResult
                .WorkspaceModel is not { } workspaceModel)
        {
            return null;
        }

        return new CleanFileGate(
            FormatBuildIdentity.Current,
            prePassResult
                .DeadCandidateFiles,
            memberReorderEnabled,
            analyses
                .CleanFiles,
            resolver,
            workspaceModel);
    }

    /// <summary>
    /// Formats <paramref name="path"/> through <paramref name="formatRunner"/> unless the memo
    /// knows it clean; records it when it comes out clean.
    /// </summary>
    public async Task<FormatResult> FormatAsync(
        bool checkOnly,
        FormatRunner formatRunner,
        string path,
        string? presuppliedSource,
        bool useWorkspace,
        CancellationToken cancellationToken)
    {
        var sourceFile
            = presuppliedSource is null
                ? await TryReadAsync(
                    path,
                    cancellationToken)
                : null;

        if (sourceFile is null)
        {
            // Rewritten by the pre-pass, or not readable: the formatter reports it as it does.
            return await formatRunner
                .FormatAsync(
                    cancellationToken: cancellationToken,
                    checkOnly: checkOnly,
                    path: path,
                    presuppliedSource: presuppliedSource,
                    useWorkspace: useWorkspace);
        }

        var key
            = KeyFor(
                path,
                sourceFile);

        if (memo
            .IsKnownClean(
                path,
                key,
                out var warnings))
        {
            Interlocked
                .Increment(
                    ref _skippedCount);

            return new FormatResult(
                path,
                FormatStatus.NoChange,
                Warnings: warnings);
        }

        var formatResult
            = await formatRunner
                .FormatAsync(
                    alreadyRead: sourceFile,
                    cancellationToken: cancellationToken,
                    checkOnly: checkOnly,
                    path: path,
                    useWorkspace: useWorkspace);

        if (formatResult.Status == FormatStatus.NoChange
            && CleanFileMemo
                .Covers(
                    deadCandidateFiles
                        ?.Contains(
                            path)
                        ?? false))
        {
            memo
                .Record(
                    path,
                    key,
                    formatResult
                        .Warnings);

            Interlocked
                .Increment(
                    ref _recordedCount);
        }

        return formatResult;
    }

    // Null on a failed read, so that the formatter reads the file itself and reports the failure.
    private static async Task<SourceFile?> TryReadAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            return await SourceFileReader
                .ReadAsync(
                    path,
                    cancellationToken);
        }
        catch (Exception exception)
        when (exception is IOException
            or UnauthorizedAccessException
            or SourceEncodingException)
        {
            return null;
        }
    }

    private CleanFileKey KeyFor(
        string path,
        SourceFile sourceFile)
        => new(
            BuildIdentity: buildIdentity,
            CompilationIdentity: memo
                .CompilationIdentityOf(
                    workspaceModel
                        .ProjectCompilationsContaining(
                            path)),
            ContentHash: CleanFileMemo
                .ContentHashOf(
                    sourceFile
                        .InputEncoding
                        .ToString(),
                    sourceFile
                        .Text),
            SettingsFingerprint: CleanFileMemo
                .SettingsFingerprintOf(
                    resolver
                        .For(
                            path),
                    memberReorderEnabled));

    /// <summary>
    /// Tells the daemon's log what the run did with the memo, and the memo itself (its
    /// <see cref="CleanFileMemo.LastSkippedCount"/> and <see cref="CleanFileMemo.LastRecordedCount"/>).
    /// </summary>
    public void SayWhatItDid(
        int fileCount)
    {
        memo
            .RecordRun(
                _recordedCount,
                _skippedCount);

        RunConsole
            .DaemonError
            .WriteLine(
                $"csf daemon: known clean: {_skippedCount} of {fileCount} file(s) skipped, {_recordedCount} recorded");
    }
}
