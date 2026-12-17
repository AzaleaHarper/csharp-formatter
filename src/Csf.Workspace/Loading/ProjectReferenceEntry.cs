namespace Csf.Workspace.Loading;

/// <summary>
/// One <c>&lt;ProjectReference&gt;</c> from a project file. <c>PrivateAssets="All"</c> stops the
/// transitive compile-reference walk at this edge. <see cref="ReferenceOutputAssembly"/> is
/// <c>false</c> for an analyzer or build-only reference: MSBuild does not reference its output
/// assembly, so treating it as a compile reference would make an analyzer project (commonly
/// <c>netstandard2.0</c>) an unresolvable cross-TFM reference that wrongly degrades the referrer.
/// </summary>
/// <remarks>
/// Only "All" is distinguished among the <c>PrivateAssets</c> kinds, because csf needs
/// nothing but the compile-reference closure.
/// </remarks>
public sealed record ProjectReferenceEntry(
    string Path,
    bool PrivateAssetsAll,
    bool ReferenceOutputAssembly = true);
