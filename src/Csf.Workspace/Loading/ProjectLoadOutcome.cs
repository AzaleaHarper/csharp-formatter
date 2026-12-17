namespace Csf.Workspace.Loading;

/// <summary>
/// The result of loading one project: the parsed <see cref="ProjectFile"/>, which is
/// always available, its <see cref="ProjectSoundness"/>, and the cause when it is not
/// <see cref="ProjectSoundness.Sound"/>.
/// </summary>
public sealed record ProjectLoadOutcome(
    ProjectFile Project,
    ProjectSoundness Soundness,
    string? Detail);
