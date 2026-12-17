using BenchmarkDotNet.Attributes;
using Csf.Domain;
using Csf.Layout;
using Csf.Layout.Rewriters;
using Csf.Layout.Rewriters.Semantic;
using Csf.Render;
using Csf.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Csf.Benchmarks;

/// <summary>
/// Whole-pipeline benchmarks: measures the realistic end-to-end cost of formatting a
/// file, plus a per-stage breakdown so a regression can be localised to parse, the
/// syntactic rewriters, the semantic rewriters or the renderer.
/// <para>
/// <see cref="MemoryDiagnoserAttribute"/> is mandatory here — the formatter is meant
/// to stay memory-light, so every benchmark reports allocated bytes alongside time.
/// </para>
/// </summary>
[MemoryDiagnoser]
public class FormatPipelineBenchmarks
{
    private Doc _builtDoc
        = null!;

    private readonly DocRenderer _docRenderer
        = new();

    // Pre-parsed / pre-rewritten artefacts so the breakdown benchmarks measure only
    // their own stage and not the work of the stages before them.
    private CompilationUnitSyntax _parsedRoot
        = null!;

    private CompilationUnitSyntax _rewrittenRoot
        = null!;

    private string _source
        = null!;

    /// <summary>
    /// The three input scales. BenchmarkDotNet runs every <c>[Benchmark]</c> once per
    /// value, so each stage is reported separately for Small / Medium / Large.
    /// </summary>
    [Params(
        InputSize.Large,
        InputSize.Medium,
        InputSize.Small)]
    public InputSize Size { get; set; }

    /// <summary>
    /// Stage 4: build the <see cref="Doc"/> tree from the already-rewritten syntax
    /// tree (visitor walk + chain-chop layer), excluding the final render.
    /// </summary>
    [Benchmark]
    public Doc BuildDoc()
    {
        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    _rewrittenRoot
                        .SyntaxTree);

        return CSharpDocBuilder
            .Build(
                _rewrittenRoot,
                semanticModel);
    }

    /// <summary>
    /// End-to-end format: parse → rewrite (semantic + syntactic) → build Doc → render.
    /// This is the headline number — the cost a caller of the formatter actually pays
    /// per file. Mirrors <c>Csf.Cli.FormatRunner.FormatAsync</c> minus disk IO and the
    /// round-trip safety check, so it measures pure formatting work.
    /// </summary>
    [Benchmark(Baseline = true)]
    public string FormatEndToEnd()
    {
        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    _source);

        var compilationUnit
            = (CompilationUnitSyntax)syntaxTree
                .GetRoot();

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        var rewrittenRoot
            = CSharpDocBuilder
                .Rewrite(
                    compilationUnit: compilationUnit,
                    model: semanticModel);

        var renderModel
            = SemanticModelProvider
                .ForSingleTree(
                    rewrittenRoot
                        .SyntaxTree);

        var doc
            = CSharpDocBuilder
                .Build(
                    rewrittenRoot,
                    renderModel);

        return _docRenderer
            .Render(
                doc);
    }

    /// <summary>Stage 1: Roslyn parse only — the unavoidable floor cost.</summary>
    [Benchmark]
    public SyntaxNode ParseOnly()
        => CSharpSyntaxTree
            .ParseText(
                _source)
            .GetRoot();

    /// <summary>Stage 5: render the pre-built <see cref="Doc"/> to formatted text.</summary>
    [Benchmark]
    public string Render()
        => _docRenderer
            .Render(
                _builtDoc);

    /// <summary>
    /// Stage 3: the semantic rewrite pipeline (spec § 6 mega-pass 1), including the
    /// <see cref="SemanticModel"/> bind it needs. This is the workspace-mode-only cost.
    /// </summary>
    [Benchmark]
    public CompilationUnitSyntax SemanticRewriters()
    {
        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    _parsedRoot
                        .SyntaxTree);

        return SemanticRewriterPipeline
            .Build(
                System
                    .Collections
                    .Frozen
                    .FrozenSet<string>
                    .Empty,
                semanticModel)
            .Run(
                _parsedRoot,
                out _);
    }

    [GlobalSetup]
    public void Setup()
    {
        _source
            = SourceFor(
                Size);

        var syntaxTree
            = CSharpSyntaxTree
                .ParseText(
                    _source);

        _parsedRoot
            = (CompilationUnitSyntax)syntaxTree
                .GetRoot();

        var semanticModel
            = SemanticModelProvider
                .ForSingleTree(
                    syntaxTree);

        _rewrittenRoot
            = CSharpDocBuilder
                .Rewrite(
                    compilationUnit: _parsedRoot,
                    model: semanticModel);

        var renderModel
            = SemanticModelProvider
                .ForSingleTree(
                    _rewrittenRoot
                        .SyntaxTree);

        _builtDoc
            = CSharpDocBuilder
                .Build(
                    _rewrittenRoot,
                    renderModel);
    }

    private static string SourceFor(
        InputSize inputSize)
        => inputSize switch
        {
            InputSize.Large => BenchmarkInputs.Large,
            InputSize.Medium => BenchmarkInputs.Medium,
            InputSize.Small => BenchmarkInputs.Small,
            _ => throw new ArgumentOutOfRangeException(
                nameof(inputSize),
                inputSize,
                null),
        };

    /// <summary>
    /// Stage 2: the syntactic <see cref="RewriterPipeline"/> in isolation, run against
    /// the pre-parsed tree. This is the file-only-mode rewrite path.
    /// </summary>
    [Benchmark]
    public CompilationUnitSyntax SyntacticRewriters()
        => RewriterPipeline
            .Default
            .Run(
                _parsedRoot);
}

/// <summary>The three benchmark input scales — see <see cref="BenchmarkInputs"/>.</summary>
public enum InputSize
{
    Large,
    Medium,
    Small,
}
