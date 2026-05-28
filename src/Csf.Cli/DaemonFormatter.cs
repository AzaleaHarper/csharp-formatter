using Csf.Daemon;
using Csf.Domain;
using Csf.Workspace;

namespace Csf.Cli;

/// <summary>
/// Builds the format delegate the <see cref="Csf.Daemon.DaemonServer"/> calls per
/// request. In Phase 1 the delegate is stateless: a fresh <see cref="FormatRunner"/>
/// is built for every call. Phase 2 will replace this with a warm-session delegate.
/// </summary>
public static class DaemonFormatter
{
    /// <summary>
    /// Returns a stateless format delegate suitable for use with
    /// <see cref="DaemonServer"/>: builds a fresh <see cref="CsfConfigResolver"/>
    /// and <see cref="FormatRunner"/> on every call.
    /// </summary>
    public static Func<string, bool, CancellationToken, Task<DaemonFormatResult>> Stateless()
        => FormatFileAsync;

    private static async Task<DaemonFormatResult> FormatFileAsync(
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

        return formatResult
            .Status switch
        {
            FormatStatus.Changed => FormatSuccess(
                DaemonFormatStatus.Changed,
                formatResult
                    .FormattedText,
                csfOptions
                    .Whitespace),
            FormatStatus.NoChange => FormatSuccess(
                DaemonFormatStatus.NoChange,
                formatResult
                    .FormattedText,
                csfOptions
                    .Whitespace),
            _ => new DaemonFormatResult(
                EndOfLine: null,
                ErrorMessage: formatResult
                    .ErrorMessage,
                FormattedText: null,
                InsertFinalNewline: null,
                Status: DaemonFormatStatus.Errored,
                Utf8Bom: null),
        };
    }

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
