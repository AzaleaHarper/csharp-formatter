using Csf.Io;
using Csf.Workspace;
using Csf.Workspace.Loading;

namespace Csf.Cli;

/// <summary>
/// CLI bridge for the whole-set pre-passes. It loads the workspace, runs the
/// parameter reorder (<see cref="WholeSetParameterReorder"/>) over every project in
/// the enclosing solution, then the member reorder (<see cref="WholeSetMemberReorder"/>)
/// over the formatting scope, and returns the result split into in-scope rewrites
/// (fed to <see cref="FormatRunner"/>) and out-of-scope caller rewrites (written
/// directly by <see cref="Program"/>).
/// </summary>
/// <remarks>
/// <para>
/// When <see cref="ProjectLoader"/> cannot produce a sound reference set the
/// parameter reorder is skipped for the whole run (spec decision 2) and
/// <see cref="PrePassResult.ReorderDisabledReason"/> explains why; the member
/// reorder — which needs no references and touches no call sites — still runs.
/// </para>
/// <para>
/// In-scope rewrites are handed to <see cref="FormatRunner"/> per file; the pre-pass
/// never writes them, so <c>--check</c> stays correct. Out-of-scope caller files are
/// returned separately for <see cref="Program"/> to write or, under <c>--check</c>,
/// to report.
/// </para>
/// </remarks>
internal static class ParameterReorderPrePass
{
    private static readonly IReadOnlyDictionary<string, string> EmptyRewrites
        = new Dictionary<string, string>();

    public static async Task<PrePassResult> RunAsync(
        IReadOnlyList<string> files)
    {
        var scope
            = files
                .Select(
                    Path.GetFullPath)
                .ToList();

        var (
            reorderDisabledReason,
            paramRewrites)
            = ParameterReorder(
                scope);

        var originalText
            = await ReadOriginalsAsync(
                scope);

        var inScope
            = MemberReorderInScope(
                originalText,
                paramRewrites,
                scope);

        var outOfScope
            = OutOfScopeRewrites(
                paramRewrites,
                scope);

        return new PrePassResult(
            inScope,
            outOfScope,
            reorderDisabledReason);
    }

    // Runs the member reorder over the formatting scope, on top of any parameter
    // rewrite, and returns the scope files whose final text differs from disk.
    private static Dictionary<string, string> MemberReorderInScope(
        Dictionary<string, string> originalText,
        IReadOnlyDictionary<string, string> paramRewrites,
        IReadOnlyList<string> scope)
    {
        var memberInputs
            = scope
                .Select(file => new WholeSetMemberReorder.FileText(file, ScopeInput(file, originalText, paramRewrites)))
                .ToList();

        var afterMembers
            = WholeSetMemberReorder.Run(
                memberInputs);

        var inScope
            = new Dictionary<string, string>(
                StringComparer.Ordinal);

        foreach (WholeSetMemberReorder.FileText fileText in afterMembers)
        {
            if (!string.Equals(
                fileText
                    .Source,
                originalText[fileText.Path],
                StringComparison.Ordinal))
            {
                inScope[fileText.Path]
                    = fileText
                        .Source;
            }
        }

        return inScope;
    }

    // Every parameter-reorder rewrite whose file is NOT in the formatting scope —
    // a caller the reorder had to touch to keep the code compiling.
    private static Dictionary<string, string> OutOfScopeRewrites(
        IReadOnlyDictionary<string, string> paramRewrites,
        IReadOnlyList<string> scope)
    {
        var scopeSet
            = new HashSet<string>(
                scope,
                StringComparer.Ordinal);

        var outOfScope
            = new Dictionary<string, string>(
                StringComparer.Ordinal);

        foreach (var(path, text) in paramRewrites)
        {
            if (!scopeSet
                .Contains(
                    path))
            {
                outOfScope[path]
                    = text;
            }
        }

        return outOfScope;
    }

    // Loads the workspace and runs the parameter reorder over the whole universe.
    // Returns the per-file rewrites (path -> text, changed files only) plus the
    // reason the reorder was skipped, if it was. Publishes the loaded workspace
    // to SemanticModelProvider so the per-file rewrite pipeline can resolve
    // symbols across project references (NSubstitute, custom fixtures, etc.)
    // instead of only the BCL.
    private static (string? DisabledReason, IReadOnlyDictionary<string, string> Rewrites) ParameterReorder(
        IReadOnlyList<string> scope)
    {
        var phaseTimings
            = string.Equals(
                Environment.GetEnvironmentVariable(
                    "CSF_PHASE_TIMINGS"),
                "1",
                StringComparison.Ordinal);

        var loadStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        var loadResult
            = ProjectLoader.Load(
                scope);

        if (loadStopwatch is not null)
        {
            Console
                .Error
                .WriteLine(
                    $"[phase]   project loader: {loadStopwatch
                        .Elapsed
                        .TotalSeconds:F2}s ({loadResult.Model?.Compilations.Count ?? 0} (project, TFM) compilations)");
        }

        if (!loadResult
            .ReorderEnabled)
        {
            return (
                loadResult
                    .DisabledReason,
                EmptyRewrites);
        }

        SemanticModelProvider.SetActiveWorkspace(
            loadResult
                .Model);

        var paramStopwatch
            = phaseTimings
                ? System
                    .Diagnostics
                    .Stopwatch
                    .StartNew()
                : null;

        try
        {
            var paramRewrites
                = WholeSetParameterReorder.Run(
                    loadResult
                        .Model!);

            if (paramStopwatch is not null)
            {
                Console
                    .Error
                    .WriteLine(
                        $"[phase]   parameter reorder: {paramStopwatch
                            .Elapsed
                            .TotalSeconds:F2}s ({paramRewrites
                            .Count} files rewritten)");
            }

            return (
                null,
                paramRewrites);
        }
        catch (ReorderConflictException reorderConflictException)
        {
            return (
                reorderConflictException
                    .Message,
                EmptyRewrites);
        }
    }

    private static async Task<Dictionary<string, string>> ReadOriginalsAsync(
        IReadOnlyList<string> scope)
    {
        var originalText
            = new Dictionary<string, string>(
                StringComparer.Ordinal);

        foreach (string file in scope)
        {
            var sourceFile
                = await SourceFileReader.ReadAsync(
                    file);

            originalText[file]
                = sourceFile
                    .Text;
        }

        return originalText;
    }

    private static string ScopeInput(
        string file,
        Dictionary<string, string> originalText,
        IReadOnlyDictionary<string, string> paramRewrites)
        => paramRewrites
            .TryGetValue(
                file,
                out string? rewritten)
            ? rewritten
            : originalText[file];

    /// <summary>The split outcome of the whole-set pre-passes.</summary>
    /// <param name="InScope">Formatting-scope files whose text the pre-pass changed.</param>
    /// <param name="OutOfScope">Out-of-scope caller files the reorder rewrote.</param>
    /// <param name="ReorderDisabledReason">
    /// Non-null when the parameter reorder was skipped for the whole run.
    /// </param>
    public sealed record PrePassResult(
        IReadOnlyDictionary<string, string> InScope,
        IReadOnlyDictionary<string, string> OutOfScope,
        string? ReorderDisabledReason);
}
