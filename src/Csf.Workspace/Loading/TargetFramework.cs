using System.Globalization;
using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>
/// A target-framework moniker (e.g. <c>net9.0</c>). <see cref="NetVersion"/> is the
/// parsed major/minor for a modern <c>net{N}.{M}</c> moniker, or <c>null</c> for any
/// other shape (<c>netstandard2.0</c>, <c>net48</c>, …) — those are out of scope and
/// resolve via the TPA fallback only.
/// </summary>
public readonly partial record struct TargetFramework(
    string Moniker)
{
    /// <summary>The major/minor version for a <c>net{N}.{M}</c> moniker, else <c>null</c>.</summary>
    public Version? NetVersion
    {
        get
        {
            var match
                = NetMonikerRegex()
                    .Match(
                        Moniker);

            if (!match
                .Success)
            {
                return null;
            }

            return new Version(
                int.Parse(
                    match
                        .Groups[1]
                        .Value,
                    CultureInfo.InvariantCulture),
                int.Parse(
                    match
                        .Groups[2]
                        .Value,
                    CultureInfo.InvariantCulture));
        }
    }

    [GeneratedRegex(
        @"^net(\d+)\.(\d+)$")]
    private static partial Regex NetMonikerRegex();

    public override string ToString()
        => Moniker;
}
