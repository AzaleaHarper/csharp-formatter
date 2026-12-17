namespace Csf.Workspace.Loading;

/// <summary>
/// The MSBuild-evaluated view of one project, from <see cref="MSBuildEvaluator"/>.
/// Unlike the shallow <see cref="ProjectFile"/> read, the SDK has resolved every
/// condition, import and <c>$(...)</c> expansion, so the target-framework list has no
/// unexpanded tokens and each TFM has its own <see cref="TfmEvaluation.DefineConstants"/>.
/// </summary>
public sealed record ProjectEvaluation(
    string ProjectFilePath,
    IReadOnlyList<string> TargetFrameworks,
    IReadOnlyDictionary<string, TfmEvaluation> TfmEvaluations);

/// <summary>
/// One target framework's evaluated properties and items; <see cref="Compile"/> holds
/// absolute paths. A multi-TFM project is evaluated once per TFM under
/// <c>-p:TargetFramework=T</c>, because without it MSBuild returns an empty
/// <see cref="Compile"/> set and an empty <c>TargetFramework</c> for such a project.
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
