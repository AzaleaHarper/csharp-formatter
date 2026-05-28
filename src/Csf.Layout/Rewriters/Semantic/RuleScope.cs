namespace Csf.Layout.Rewriters.Semantic;

/// <summary>
/// Whether a rewriter's output for one file can depend on other files in the workspace.
/// Drives <see cref="SemanticRewriterPipeline.HasCrossFileRules"/>, which in turn decides
/// whether <c>Csf.Io.FormatCache</c> must extend its key with a workspace-content
/// fingerprint so cross-file effects never serve stale cached output.
/// (Csf.Io is not a dependency of Csf.Layout — the cref is therefore left as <c>...</c>
/// so a future <c>GenerateDocumentationFile</c> build does not emit an unresolved-cref
/// warning.)
/// </summary>
public enum RuleScope
{
    /// <summary>Output depends only on this file's content + the resolved config.</summary>
    IntraFile,

    /// <summary>
    /// Output may depend on other files' content (cross-file symbol resolution,
    /// cross-file rename, etc.). Files formatted with this rule enabled have their
    /// FormatCache key extended with a workspace-content fingerprint.
    /// </summary>
    CrossFile,
}
