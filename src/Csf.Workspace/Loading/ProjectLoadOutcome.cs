namespace Csf.Workspace.Loading;

/// <summary>
/// The result of attempting to load one project: the parsed <see cref="ProjectFile"/>
/// (always available — it carries the dependency edges and declared C# version), its
/// <see cref="ProjectSoundness"/>, and a human-readable cause when not <see cref="ProjectSoundness.Sound"/>.
/// </summary>
public sealed record ProjectLoadOutcome(
    ProjectFile Project,
    ProjectSoundness Soundness,
    string? Detail);
