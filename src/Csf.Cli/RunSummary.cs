namespace Csf.Cli;

/// <summary>
/// The last line of a run over files: how many changed (or, under <c>--check</c>, would)
/// and how many csf refused. A run that changed nothing and refused nothing has no such line.
/// </summary>
internal static class RunSummary
{
    /// <summary>
    /// The line for a run with <paramref name="changed"/> files formatted or rewritten and
    /// <paramref name="refused"/> files reported with <c>error:</c>; null when both are zero.
    /// </summary>
    public static string? Line(
        int changed,
        bool checkOnly,
        int refused)
    {
        List<string> parts
            = [];

        if (changed > 0)
        {
            parts.Add(
                checkOnly
                    ? $"{changed} would change"
                    : $"{changed} changed");
        }

        if (refused > 0)
        {
            parts.Add($"{refused} refused");
        }

        return parts.Count == 0
            ? null
            : string.Join(
                ", ",
                parts);
    }
}
