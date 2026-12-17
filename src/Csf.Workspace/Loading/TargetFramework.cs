using System.Globalization;
using System.Text.RegularExpressions;

namespace Csf.Workspace.Loading;

/// <summary>
/// A target-framework moniker such as <c>net9.0</c>. At most one of the version
/// properties is non-null; a moniker that is neither <c>net{N}.{M}</c>,
/// <c>netcoreapp{N}.{M}</c> nor <c>netstandard{N}.{M}</c> (<c>net48</c>, …) resolves
/// through the host-runtime fallback only.
/// </summary>
public readonly partial record struct TargetFramework(
    string Moniker)
{
    /// <summary>The moniker without its platform suffix: <c>net9.0-windows</c> → <c>net9.0</c>.</summary>
    public string BaseMoniker
    {
        get
        {
            var dashIndex
                = Moniker
                    .IndexOf(
                        '-',
                        StringComparison.Ordinal);

            return dashIndex < 0
                ? Moniker
                : Moniker[..dashIndex];
        }
    }

    /// <summary>The major/minor version for a <c>netcoreapp{N}.{M}</c> moniker, else <c>null</c>.</summary>
    public Version? NetCoreAppVersion
    {
        get
        {
            var match
                = NetCoreAppMonikerRegex()
                    .Match(
                        BaseMoniker);

            if (!match
                .Success)
            {
                return null;
            }

            return new Version(
                int
                    .Parse(
                        match
                            .Groups[1]
                            .Value,
                        CultureInfo.InvariantCulture),
                int
                    .Parse(
                        match
                            .Groups[2]
                            .Value,
                        CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The major/minor version for a <c>netstandard{N}.{M}</c> moniker, else <c>null</c>.</summary>
    public Version? NetStandardVersion
    {
        get
        {
            var match
                = NetStandardMonikerRegex()
                    .Match(
                        BaseMoniker);

            if (!match
                .Success)
            {
                return null;
            }

            return new Version(
                int
                    .Parse(
                        match
                            .Groups[1]
                            .Value,
                        CultureInfo.InvariantCulture),
                int
                    .Parse(
                        match
                            .Groups[2]
                            .Value,
                        CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The major/minor version for a <c>net{N}.{M}</c> moniker, else <c>null</c>.</summary>
    public Version? NetVersion
    {
        get
        {
            var match
                = NetMonikerRegex()
                    .Match(
                        BaseMoniker);

            if (!match
                .Success)
            {
                return null;
            }

            return new Version(
                int
                    .Parse(
                        match
                            .Groups[1]
                            .Value,
                        CultureInfo.InvariantCulture),
                int
                    .Parse(
                        match
                            .Groups[2]
                            .Value,
                        CultureInfo.InvariantCulture));
        }
    }

    public override string ToString()
        => Moniker;

    [GeneratedRegex(@"^netcoreapp(\d+)\.(\d+)$")]
    private static partial Regex NetCoreAppMonikerRegex();

    [GeneratedRegex(@"^net(\d+)\.(\d+)$")]
    private static partial Regex NetMonikerRegex();

    [GeneratedRegex(@"^netstandard(\d+)\.(\d+)$")]
    private static partial Regex NetStandardMonikerRegex();
}
