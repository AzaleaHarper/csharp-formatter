using System.Globalization;

namespace Csf.Workspace.Loading;

/// <summary>
/// Derives the preprocessor symbols Roslyn must parse a file with so that
/// conditionally-compiled (<c>#if</c>) call sites are visible to the reorder.
/// Covers the modern <c>net{N}.0</c> monikers — the implicit framework symbols the
/// .NET SDK injects — plus the project's own <c>DefineConstants</c>.
/// </summary>
public static class PreprocessorSymbols
{
    // The first .NET (post-Core) major version that defines a NET{N}_0 symbol.
    private const int FirstNetMajor
        = 5;

    public static IReadOnlyList<string> For(
        IReadOnlyList<string> defineConstants,
        TargetFramework targetFramework)
    {
        List<string> symbols
            = new();

        AddFrameworkSymbols(
            symbols,
            targetFramework);

        foreach (string defineConstant in defineConstants)
        {
            if (defineConstant.Length > 0)
            {
                symbols
                    .Add(
                        defineConstant);
            }
        }

        return symbols;
    }

    private static void AddFrameworkSymbols(
        List<string> symbols,
        TargetFramework targetFramework)
    {
        var version
            = targetFramework
                .NetVersion;

        if (version is null)
        {
            return;
        }

        symbols
            .Add(
                "NET");

        symbols
            .Add(
                "NETCOREAPP");

        for (
            int major = FirstNetMajor;
            major <= version.Major;
            major++)
        {
            symbols
                .Add(
                    string
                        .Create(
                            CultureInfo.InvariantCulture,
                            $"NET{major}_0_OR_GREATER"));
        }

        symbols
            .Add(
                string
                    .Create(
                        CultureInfo.InvariantCulture,
                        $"NET{version
                            .Major}_{version
                            .Minor}"));
    }
}
