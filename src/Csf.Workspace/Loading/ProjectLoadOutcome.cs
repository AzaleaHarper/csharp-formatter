namespace Csf.Workspace.Loading;

/// <summary>
/// The result of loading one project: the parsed <see cref="ProjectFile"/>, which is
/// always available, its <see cref="ProjectSoundness"/>, and the cause when it is not
/// <see cref="ProjectSoundness.Sound"/>.
/// </summary>
public sealed record ProjectLoadOutcome(
    ProjectFile Project,
    ProjectSoundness Soundness,
    string? Detail)
{
    /// <summary>
    /// Whether csf saw every project that could call into this one: false for one the
    /// repository scan did not cover (<see cref="SolutionScope.WithConsumersUnseen"/>), whose
    /// signatures, and the families they take part in, the reorder leaves as they are.
    /// </summary>
    public bool ConsumersSeen { get; init; }
        = true;
}
