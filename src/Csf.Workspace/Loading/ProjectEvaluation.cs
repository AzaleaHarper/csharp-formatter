namespace Csf.Workspace.Loading;

/// <summary>
/// The fully MSBuild-evaluated view of one project: its resolved target frameworks
/// and, for each TFM, the per-framework evaluation (<see cref="TfmEvaluation"/>).
/// Unlike <see cref="ProjectFile"/> — a shallow <c>XDocument</c> approximation — these
/// values come from <c>dotnet msbuild -getProperty/-getItem</c>, so conditions, imports
/// and <c>$(...)</c> expansions are all resolved by the SDK. <see cref="TargetFrameworks"/>
/// is the evaluated list (no phantom <c>$(...)</c> tokens — #237) and the per-TFM
/// <see cref="TfmEvaluation.DefineConstants"/> are the real per-framework symbols
/// (#245/#246), which a single shallow read could not distinguish.
/// </summary>
/// <remarks>
/// Produced by <see cref="MSBuildEvaluator.Evaluate"/>. Slice 1 only constructs and
/// returns this; wiring it into <see cref="ProjectLoader"/> (replacing the hand-rolled
/// extractors behind the §3 shallow-parse fallback) is slice 2.
/// </remarks>
public sealed record ProjectEvaluation(
    string ProjectFilePath,
    IReadOnlyList<string> TargetFrameworks,
    IReadOnlyDictionary<string, TfmEvaluation> TfmEvaluations);

/// <summary>
/// One target framework's fully-evaluated properties and items. <see cref="Compile"/>
/// holds absolute paths (MSBuild's <c>%(FullPath)</c>); <see cref="ProjectReferences"/>
/// carries each reference's path plus its <c>PrivateAssets</c> metadata. A multi-TFM
/// project yields one of these per TFM, evaluated under <c>-p:TargetFramework=T</c> (the
/// per-TFM call is required — a call without it returns an empty <see cref="Compile"/>
/// set and an empty <c>TargetFramework</c> for a multi-TFM project).
/// </summary>
public sealed record TfmEvaluation(
    string? AssemblyName,
    IReadOnlyList<string> Compile,
    string DefineConstants,
    bool ImplicitUsings,
    string? LangVersion,
    string? Nullable,
    string? OutputType,
    IReadOnlyList<ProjectReferenceEntry> ProjectReferences,
    string? RootNamespace);
