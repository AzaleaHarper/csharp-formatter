using Csf.Io;
using Csf.Layout;
using Csf.Layout.Rewriters;
using Csf.Render;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Cli;

public enum FormatStatus
{
    Changed,
    Errored,
    NoChange,
}

/// <summary>
/// Outcome of formatting one file. <see cref="Warnings"/> carries the non-fatal
/// advisory messages the semantic pipeline collected (spec § 4.12) — e.g. a public
/// member a naming rewriter declined to rename — for the CLI to surface to the user.
/// </summary>
public sealed record FormatResult(
    string Path,
    FormatStatus Status,
    string? ErrorMessage = null,
    IReadOnlyList<string>? Warnings = null)
{
    public IReadOnlyList<string> Warnings { get; init; } = Warnings ?? [];
}

/// <summary>
/// Orchestrates a single file through the pipeline:
///   read → parse → CSharpDocBuilder → DocRenderer → round-trip-check → write/check.
/// </summary>
public sealed class FormatRunner
{
    private readonly DocRenderer _renderer = new();

    /// <summary>
    /// Formats one file. <paramref name="presuppliedSource"/>, when non-null, is the
    /// text the whole-set parameter-reorder pre-pass produced for this file — the
    /// formatter parses that instead of re-reading the file, so the pre-pass's
    /// cross-file reorder feeds the per-file pipeline. Change detection still compares
    /// the final output to the ORIGINAL on-disk text, so <c>--check</c> reports a file
    /// the pre-pass would alter even though the pre-pass itself never writes.
    /// </summary>
    public async Task<FormatResult> FormatAsync(
        bool checkOnly,
        string path,
        string? presuppliedSource = null,
        bool useWorkspace = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var sourceFile = await SourceFileReader.ReadAsync(
                path,
                cancellationToken);

            string originalText
                = sourceFile
                    .Text;

            var inputText = presuppliedSource ?? originalText;

            var syntaxTree = CSharpSyntaxTree.ParseText(
                inputText,
                cancellationToken: cancellationToken);

            var parseErrors
                = syntaxTree
                    .GetDiagnostics(
                        cancellationToken)
                    .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                    .ToList();

            if (parseErrors.Count > 0)
            {
                return new FormatResult(
                    path,
                    FormatStatus.Errored,
                    $"parse error: {parseErrors[0]}");
            }

            var root = (CompilationUnitSyntax)syntaxTree
                .GetRoot(
                    cancellationToken);

            // Author-tag TODO-family markers (spec § 4.12) — this pass runs
            // FIRST, on the freshly parsed tree, so each comment's line number
            // still matches the file git blame indexed. Skipped when the input
            // did not come straight from disk (presupplied line numbers may not
            // match the blamed file) or when there is no marker (the blame gate).
            if (presuppliedSource is null
                && TodoAuthorRewriter.ContainsMarker(inputText))
            {
                var blame = GitBlameProvider.Blame(
                    path);

                if (blame is not null)
                {
                    root = (CompilationUnitSyntax)new TodoAuthorRewriter(
                        blame)
                        .Visit(
                            root)!;

                    syntaxTree
                        = root
                            .SyntaxTree;
                }
            }

            // Workspace mode supplies a SemanticModel so CSharpDocBuilder can run the
            // semantic rewrite pipeline (spec § 6 mega-pass 1). With --no-workspace the
            // model is null and the semantic rewrites degrade to warnings (spec § 4.12).
            var model
                = useWorkspace
                    ? SemanticModelProvider.ForSingleTree(
                        syntaxTree)
                    : null;

            var rewrittenRoot = CSharpDocBuilder.Rewrite(
                root,
                model,
                out var warnings);

            // The chain-chop layer (spec § 4.4) classifies each member-access link's
            // receiver as a type vs a value via a SemanticModel. The pre-format rewrites
            // produce a fresh tree, so the rewrite-time `model` no longer maps to the
            // rewritten nodes — build a model bound to the REWRITTEN tree for the render.
            var renderModel
                = useWorkspace
                    ? SemanticModelProvider.ForSingleTree(
                        rewrittenRoot
                            .SyntaxTree)
                    : null;

            var doc = CSharpDocBuilder.Build(
                rewrittenRoot,
                renderModel);

            var formatted
                = _renderer
                    .Render(
                        doc);

            // Round-trip compares the formatter's output to the REWRITTEN tree, not the
            // original parse: the rewrite (e.g. attribute-list splitting) is part of the
            // formatter's structural contract, so we expect the output to match it.
            if (!RoundTripCheck.IsSafe(
                rewrittenRoot
                    .SyntaxTree,
                formatted,
                out string? reason))
            {
                return new FormatResult(
                    path,
                    FormatStatus.Errored,
                    $"round-trip check failed: {reason}");
            }

            if (formatted == originalText)
            {
                return new FormatResult(
                    path,
                    FormatStatus.NoChange,
                    Warnings: warnings);
            }

            if (!checkOnly)
            {
                await SourceFileWriter.WriteAsync(
                    path,
                    formatted,
                    cancellationToken);
            }

            return new FormatResult(
                path,
                FormatStatus.Changed,
                Warnings: warnings);
        }
        catch (NotImplementedException ex)
        {
            return new FormatResult(
                path,
                FormatStatus.Errored,
                $"unsupported in Plan 2: {ex
                    .Message}");
        }
        catch (Exception ex)
        {
            return new FormatResult(
                path,
                FormatStatus.Errored,
                ex
                    .Message);
        }
    }
}
