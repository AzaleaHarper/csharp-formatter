namespace Csf.Cli.Tests;

/// <summary>
/// The built <c>csf</c> binary. The test assembly sits in
/// <c>test/Csf.Cli.Tests/bin/{Configuration}/net11.0/</c> and csf in
/// <c>src/Csf.Cli/bin/{Configuration}/net11.0/</c>, so the configuration and the repo root both
/// come from the test assembly's path.
/// </summary>
internal static class CsfBinaryPath
{
    public static string Resolve()
    {
        var thisAssemblyDir
            = Path.GetDirectoryName(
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

        return Path.Combine(
            repoRoot,
            "src",
            "Csf.Cli",
            "bin",
            configuration,
            "net11.0",
            "csf");
    }
}
