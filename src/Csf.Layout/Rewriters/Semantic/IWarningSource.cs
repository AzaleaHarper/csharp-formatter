namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// A semantic rewriter that, in addition to rewriting the tree, records non-fatal
/// advisory messages for the user — e.g. a public member it deliberately did
/// <em>not</em> rename because doing so would break callers (spec § 4.12).
/// <see cref="SemanticRewriterPipeline"/> collects these from every pass it runs
/// so they can be surfaced through <c>FormatRunner</c> to the CLI.
/// </summary>
public interface IWarningSource
{
    /// <summary>Advisory messages collected while visiting the tree.</summary>
    IReadOnlyList<string> Warnings { get; }
}
