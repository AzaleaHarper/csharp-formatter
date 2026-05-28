namespace Csf.Workspace.Loading;

/// <summary>
/// One <c>&lt;ProjectReference&gt;</c> from a project file, paired with the
/// <c>PrivateAssets</c> metadata that decides whether the reference's transitive
/// closure propagates to consumers of the parent project. Plain references
/// propagate; references with <c>PrivateAssets="All"</c> (or all asset kinds set
/// privately) stop the transitive walk at that edge.
/// </summary>
/// <remarks>
/// MSBuild allows <c>PrivateAssets</c> as either an XML attribute or a child
/// element; both are accepted on parse (see <see cref="ProjectFile"/>). csf only
/// distinguishes "All" from "anything else" — finer-grained asset kinds
/// (<c>build</c>, <c>analyzers</c>, etc.) are not modelled because csf only
/// needs the compile-reference closure.
/// </remarks>
public sealed record ProjectReferenceEntry(
    string Path,
    bool PrivateAssetsAll);
