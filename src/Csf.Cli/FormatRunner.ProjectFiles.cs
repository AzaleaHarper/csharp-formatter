using Csf.Domain;
using Csf.Io;
using Csf.Layout;
using Csf.ProjectFiles;
using Csf.Razor;

namespace Csf.Cli;

public sealed partial class FormatRunner
{
    /// <summary>Whether csf formats the file as a project file (spec § 16).</summary>
    internal static bool IsProjectFile(
        string path)
        => ProjectFormatter.IsProjectFile(path);

    /// <summary>
    /// Whether the file's layout, and what the reorders may do, hang on the project around it:
    /// a C# file's do, a view and a project file are read by themselves.
    /// </summary>
    internal static bool NeedsItsProject(
        string path)
        => !IsView(path)
        && !IsProjectFile(path);

    // A project file needs no project: its layout reads its own text alone. The check reads the
    // bytes that are about to be written.
    private static FormattedText FormatProjectFile(
        CsfOptions csfOptions,
        string originalText,
        string path,
        string pipelineText,
        WhitespaceOptions whitespace)
    {
        var sortReferences
            = csfOptions.RuleEnabled(ProjectFormatter.SortReferencesRuleId);

        var project
            = ProjectFormatter.Format(
                sortReferences,
                pipelineText);

        if (project.IsError)
        {
            return new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.Errored,
                    ErrorColumn: project.Column,
                    ErrorLine: project.Line,
                    ErrorMessage: $"parse error: {project.Message}"));
        }

        if (project.Text is not { } formatted)
        {
            return new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.NoChange,
                    Warnings: [
                        $"left unchanged: {project.Message}",
                    ]));
        }

        var failure
            = ProjectCheck.Failure(
                originalText,
                SourceFileWriter.FinalizedBytes(
                    FinalizeWhitespace(
                        formatted,
                        whitespace),
                    path,
                    whitespace.Utf8Bom),
                whitespace.LineEnding,
                sortReferences);

        return failure is null
            ? new FormattedText(
                LeftAlone: null,
                new FixedPoint(
                    Failure: null,
                    Formatted: formatted,
                    ReachedFixedPoint: true,
                    RewrittenRoot: null!,
                    Warnings: []),
                whitespace)
            : new FormattedText(
                new FormatResult(
                    path,
                    FormatStatus.Errored,
                    ErrorMessage: $"project check failed: {failure}{LeftAsItIs}"));
    }

    private static bool IsGeneratedProjectFile(
        CsfOptions csfOptions,
        string originalText,
        string path)
        => GeneratedCode.FromEditorConfig(csfOptions.RawKeys)
        ?? GeneratedCode.HasGeneratedName(path)
            || ProjectFormatter.HeaderComments(originalText)
                .Any(GeneratedCode.HasMarker);

    private static bool IsSkipped(
        string text,
        string path)
        => IsProjectFile(path)
        ? ProjectFormatter.IsSkipped(text)
        : IsView(path)
            ? ViewSkipMarker.IsPresent(text)
            : FormatSkipMarker.IsPresent(text);
}
