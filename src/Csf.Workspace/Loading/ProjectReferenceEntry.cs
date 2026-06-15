namespace Csf.Workspace.Loading;

/// <summary>
/// One <c>&lt;ProjectReference&gt;</c> from a project file. <see cref="PrivateAssetsAll"/> decides
/// whether the reference's transitive closure propagates to consumers of the parent project (a
/// reference with <c>PrivateAssets="All"</c> stops the transitive walk at that edge).
/// <see cref="ReferenceOutputAssembly"/> is <c>false</c> for an ANALYZER / build-only reference
/// (<c>ReferenceOutputAssembly="false"</c>, typically with <c>OutputItemType="Analyzer"</c>):
/// MSBuild does not reference its output assembly, so it contributes no compile-time types and csf
/// must NOT treat it as a compile reference — an analyzer project (commonly <c>netstandard2.0</c>)
/// referenced from a <c>net{N}</c> project would otherwise be an unresolvable cross-TFM compile
/// reference that wrongly DEGRADES the referrer. Defaults <c>true</c> (a normal compile reference).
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
    bool PrivateAssetsAll,
    bool ReferenceOutputAssembly = true);
