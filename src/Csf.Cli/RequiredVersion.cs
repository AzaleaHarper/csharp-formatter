using System.Globalization;

namespace Csf.Cli;

/// <summary>
/// The <c>csf_required_version</c> key. A repository names the csf it is formatted with as
/// <c>major.minor</c>; a patch number may follow and is not compared, so a patch release
/// never stops anyone. A csf of another major or minor version stops before it formats a
/// file and prints the install line for the version asked for: csf's output changes
/// between minor versions, and two people on two versions would reformat each other's lines.
/// </summary>
internal static class RequiredVersion
{
    /// <summary>The exit code of a run csf could not start, as for a bad command line.</summary>
    internal const int ExitCode
        = 3;

    internal const string Key
        = "csf_required_version";

    /// <summary>
    /// What to say when <paramref name="runningVersion"/> is not the version
    /// <paramref name="required"/> asks for, or when <paramref name="required"/> is not a
    /// version; null when the run may go on.
    /// </summary>
    internal static string? Refusal(
        string required,
        string runningVersion,
        bool onWindows)
    {
        if (Parse(required) is not { } asked)
        {
            return $"csf: {Key} = {required} is not a version; write major.minor, as in {Key} = 1.2";
        }

        if (Parse(
            NumberOf(runningVersion)) is { } running
            && running.Major == asked.Major
            && running.Minor == asked.Minor)
        {
            return null;
        }

        var tag
            = $"v{asked.Major}.{asked.Minor}.{asked.Patch ?? 0}";

        var installLine
            = onWindows
            ? $@".\scripts\install.ps1 -Version {tag}"
            : $"scripts/install.sh --version {tag}";

        return $"csf: this repository asks for csf {asked.Major}.{asked.Minor} ({Key} in .editorconfig); this is csf {runningVersion}\ncsf: install it with: {installLine}";
    }

    private static (int Major, int Minor, int? Patch)? Parse(
        string text)
    {
        var parts
            = text
                .Trim()
                .Split('.');

        if (parts.Length is not (2 or 3)
            || !parts.All(
                part => int.TryParse(
                    part,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out _)))
        {
            return null;
        }

        var numbers
            = parts
                .Select(
                    part => int.Parse(
                        part,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture))
                .ToArray();

        return (numbers[0],
                numbers[1],
                numbers.Length == 3
                    ? numbers[2]
                    : null);
    }

    // The number of an informational version: what stands before a pre-release label or a
    // commit, as 0.3.0 in 0.3.0-dev+1a2b3c4d5.
    private static string NumberOf(
        string informationalVersion)
        => informationalVersion.Split(
            '-',
            '+')[0];

    /// <summary>
    /// The refusal for a run over files whose configs are <paramref name="rawKeysOfFiles"/>:
    /// every value of the key the files see must let the run go on. Null when no file names
    /// a version, or when each one names this one.
    /// </summary>
    internal static string? RefusalFor(
        IEnumerable<IReadOnlyDictionary<string, string>> rawKeysOfFiles,
        string runningVersion)
        => rawKeysOfFiles
            .Select(
                rawKeys => rawKeys.TryGetValue(
                    Key,
                    out var required)
                    ? required
                    : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(
                required => Refusal(
                    required,
                    runningVersion,
                    OperatingSystem.IsWindows()))
            .FirstOrDefault(refusal => refusal is not null);
}
