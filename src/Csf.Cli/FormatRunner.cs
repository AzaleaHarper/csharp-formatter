using Csf.Io;
using Csf.Layout;
using Csf.Layout.Rewriters;
using Csf.Render;
using Csf.Workspace;
using Csf.Workspace.Loading;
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
    public IReadOnlyList<string> Warnings { get; init; }
        = Warnings ?? [];
}

/// <summary>
/// Orchestrates a single file through the pipeline:
///   read → parse → CSharpDocBuilder → DocRenderer → round-trip-check → write/check.
/// </summary>
public sealed class FormatRunner
{
    private readonly FormatCache? _cache;

    private readonly DocRenderer _renderer
        = new();

    /// <summary>
    /// <paramref name="cache"/> is the incremental format cache, or null to disable
    /// caching (the default — keeps every existing caller uncached).
    /// </summary>
    public FormatRunner(
        FormatCache? cache = null)
        => _cache = cache;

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
            var sourceFile
                = await SourceFileReader.ReadAsync(
                    path,
                    cancellationToken);

            string originalText
                = sourceFile
                    .Text;

            var inputText
                = presuppliedSource ?? originalText;

            // Incremental cache. A marker-bearing file's output depends on git
            // blame (TODO author tagging), which the key does not capture, so
            // such files are never cached.
            var cacheKey
                = _cache is not null && !TodoAuthorRewriter.ContainsMarker(inputText)
                    ? FormatCache.ComputeKey(
                        inputText,
                        useWorkspace)
                    : null;

            if (cacheKey is not null
                && _cache!.TryGet(path, cacheKey)is { } cachedOutput)
            {
                return await Finish(
                    checkOnly,
                    cachedOutput,
                    originalText,
                    path,
                    [],
                    cancellationToken);
            }

            // Pass the file path so SemanticModelProvider.ForSingleTree can match this
            // tree to the workspace's per-file compilation (full project graph) instead
            // of falling back to the BCL-only model. Without a FilePath, the workspace
            // lookup keys nothing and rewriters see no project references.
            var syntaxTree
                = CSharpSyntaxTree.ParseText(
                    inputText,
                    cancellationToken: cancellationToken,
                    path: path);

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

            var root
                = (CompilationUnitSyntax)syntaxTree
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
                var blame
                    = GitBlameProvider.Blame(
                        path);

                if (blame is not null)
                {
                    root
                        = (CompilationUnitSyntax)new TodoAuthorRewriter(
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

            // Version-gated syntax upgrades must respect the file's project's
            // effective C# version, or the output fails to compile under the real
            // language version (file-scoped namespaces need C# 10 → CS8370; raw
            // string literals need C# 11 → CS8936/CS8967). A multi-targeting
            // library that also targets netstandard2.0 / net4xx compiles every
            // file under the LOWEST version. In single-file mode (no workspace)
            // both return true and csf keeps its default behaviour.
            var fileScopedNamespacesAllowed
                = !useWorkspace || SemanticModelProvider.Allows(LanguageFeature.FileScopedNamespaces, path);

            var newlinesInInterpolationsAllowed
                = !useWorkspace || SemanticModelProvider.Allows(LanguageFeature.NewlinesInInterpolations, path);

            var notPatternAllowed
                = !useWorkspace || SemanticModelProvider.Allows(LanguageFeature.NotPattern, path);

            var rawStringLiteralsAllowed
                = !useWorkspace || SemanticModelProvider.Allows(LanguageFeature.RawStringLiterals, path);

            var targetTypedDefaultAllowed
                = !useWorkspace || SemanticModelProvider.Allows(LanguageFeature.TargetTypedDefault, path);

            var targetTypedNewAllowed
                = !useWorkspace || SemanticModelProvider.Allows(LanguageFeature.TargetTypedNew, path);

            var rewrittenRoot
                = CSharpDocBuilder.Rewrite(
                    root,
                    model,
                    out var warnings,
                    fileScopedNamespacesAllowed,
                    notPatternAllowed,
                    rawStringLiteralsAllowed,
                    targetTypedDefaultAllowed,
                    targetTypedNewAllowed);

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

            var doc
                = CSharpDocBuilder.Build(
                    rewrittenRoot,
                    renderModel,
                    newlinesInInterpolationsAllowed);

            // Roslyn's NormalizeWhitespace() — spliced in by several visitors to render
            // a node's header/expression — defaults to \r\n regardless of OS, while the
            // Doc renderer emits \n. That mix leaks CRLF into otherwise-LF output, so the
            // --check comparison (byte-exact) sees a difference the writer would erase
            // (SourceFileWriter normalizes newlines on write) — a phantom non-idempotency.
            // Normalize here so the comparison matches what gets written.
            var formatted
                = NormalizeNewlines(
                    _renderer
                        .Render(
                            doc));

            // Round-trip compares the formatter's output to the REWRITTEN tree, not the
            // original parse: the rewrite (e.g. attribute-list splitting) is part of the
            // formatter's structural contract, so we expect the output to match it.
            if (!RoundTripCheck.IsSafe(
                rewrittenRoot
                    .SyntaxTree,
                formatted,
                out string? reason))
            {
                MaybeDumpRoundTripFailureArtifacts(
                    formatted,
                    path,
                    rewrittenRoot);

                // The per-file pipeline produced unsafe output, but the
                // pre-pass parameter-reorder text (`presuppliedSource`) IS
                // safe — the pre-pass has its own correctness guarantees
                // (declarations and call sites rewrite atomically per the
                // safety gate; the pre-pass parses and round-trip-checks its
                // own output). Writing the pre-pass text keeps the cross-file
                // call sites consistent with reordered declarations even when
                // a later semantic rewriter mangles the same file. The user
                // sees the parameter changes but not the cosmetic reformat;
                // a follow-up format pass picks up the per-file pipeline once
                // the renderer bug is fixed.
                if (presuppliedSource is not null
                    && presuppliedSource != originalText)
                {
                    // Surface the downgrade: the file got the pre-pass's parameter
                    // reorder but NOT the per-file reformat (the render failed its
                    // round-trip check). Reporting it as a warning keeps a failed
                    // render from looking like a clean reformat.
                    return await Finish(
                        checkOnly,
                        presuppliedSource,
                        originalText,
                        path,
                        [
                            ..warnings,
                            $"round-trip check failed; wrote parameter-reorder output only, skipped reformat ({reason})"
                        ],
                        cancellationToken);
                }

                return new FormatResult(
                    path,
                    FormatStatus.Errored,
                    $"round-trip check failed: {reason}");
            }

            // Store only zero-warning files: a cache hit returns no warnings,
            // so an entry must come from a run that itself produced none.
            if (cacheKey is not null
                && warnings.Count == 0)
            {
                _cache!
                    .Store(
                        path,
                        formatted,
                        cacheKey);
            }

            return await Finish(
                checkOnly,
                formatted,
                originalText,
                path,
                warnings,
                cancellationToken);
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

    /// <summary>
    /// Shared tail for both the cache-hit and freshly-formatted paths: reports
    /// <see cref="FormatStatus.NoChange"/> or <see cref="FormatStatus.Changed"/>
    /// against the original on-disk text, writing the file unless <paramref name="checkOnly"/>.
    /// </summary>
    // Collapse \r\n and bare \r to \n, matching SourceFileWriter's write-time
    // normalization. Keeps the in-memory comparison consistent with what is written.
    private static string NormalizeNewlines(
        string text)
        => text
            .Replace(
                "\r\n",
                "\n")
            .Replace(
                "\r",
                "\n");

    /// <summary>
    /// When the diagnostic flag <c>CSF_DEBUG_DUMP_BROKEN=1</c> is set, writes four
    /// artifacts next to the source file so a round-trip-check failure can be
    /// triaged offline:
    /// <list type="bullet">
    ///   <item><c>{path}.csf-broken</c> — the renderer's raw output.</item>
    ///   <item><c>{path}.csf-rewritten</c> — the rewriter's pre-render tree as canonical text.</item>
    ///   <item><c>{path}.csf-broken.norm</c> — broken's reparse, NormalizeWhitespace'd
    ///       (matches one side of the structural compare).</item>
    ///   <item><c>{path}.csf-rewritten.norm</c> — rewritten's NormalizeWhitespace'd form
    ///       (matches the other side).</item>
    /// </list>
    /// A <c>diff</c> of the two <c>.norm</c> files isolates the structural
    /// difference that failed the round-trip. Default-off — opt-in only.
    /// </summary>
    private static void MaybeDumpRoundTripFailureArtifacts(
        string formatted,
        string path,
        CompilationUnitSyntax rewrittenRoot)
    {
        if (Environment.GetEnvironmentVariable("CSF_DEBUG_DUMP_BROKEN") != "1")
        {
            return;
        }

        File.WriteAllText(
            $"{path}.csf-broken",
            formatted);

        File.WriteAllText(
            $"{path}.csf-rewritten",
            rewrittenRoot
                .ToFullString());

        File.WriteAllText(
            $"{path}.csf-broken.norm",
            CSharpSyntaxTree
                .ParseText(
                    formatted)
                .GetRoot()
                .NormalizeWhitespace()
                .ToFullString());

        File.WriteAllText(
            $"{path}.csf-rewritten.norm",
            rewrittenRoot
                .NormalizeWhitespace()
                .ToFullString());
    }

    private static async Task<FormatResult> Finish(
        bool checkOnly,
        string formatted,
        string originalText,
        string path,
        IReadOnlyList<string> warnings,
        CancellationToken cancellationToken)
    {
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
}
