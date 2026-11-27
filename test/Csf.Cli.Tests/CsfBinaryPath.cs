namespace Csf.Cli.Tests;

/// <summary>
/// Resolves the path to the built <c>csf</c> binary used by the PTY
/// integration tests. The test assembly lives at
/// <c>test/Csf.Cli.Tests/bin/{Configuration}/net11.0/Csf.Cli.Tests.dll</c>;
/// the csf binary lives at
/// <c>src/Csf.Cli/bin/{Configuration}/net11.0/csf</c>. We derive the
/// configuration and repo root from the test assembly path.
/// </summary>
internal static class CsfBinaryPath
{
    public static string Resolve()
    {
        var thisAssemblyDir
            = Path
                .GetDirectoryName(
                    typeof(CsfBinaryPath)
                        .Assembly
                        .Location)
                ?? throw new InvalidOperationException(
                    "Cannot resolve test assembly directory.");

        var configuration
            = new DirectoryInfo(
                thisAssemblyDir)
                .Parent
                ?.Name
                ?? throw new InvalidOperationException(
                    "Cannot resolve build configuration from test assembly directory.");

        var repoRoot
            = new DirectoryInfo(
                thisAssemblyDir)
                .Parent
                ?.Parent
                ?.Parent
                ?.Parent
                ?.Parent
                ?.FullName
                ?? throw new InvalidOperationException(
                    "Cannot resolve repo root from test assembly directory.");

        return Path
            .Combine(
                repoRoot,
                "src",
                "Csf.Cli",
                "bin",
                configuration,
                "net11.0",
                "csf");
    }
}
