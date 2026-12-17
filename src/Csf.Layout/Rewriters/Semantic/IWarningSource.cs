namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// A semantic rewriter that also records non-fatal advisory messages for the user, such as
/// a public member it deliberately left alone because changing it would break callers.
/// <see cref="SemanticRewriterPipeline"/> collects them from every pass it runs.
/// </summary>
public interface IWarningSource
{
    /// <summary>Advisory messages collected while visiting the tree.</summary>
    IReadOnlyList<string> Warnings { get; }
}
