namespace Csf.Cli.Tests;

/// <summary>The dotnet host on this machine, for tests that run csf as <c>dotnet csf.dll</c>.</summary>
internal static class DotnetHost
{
    public static string Resolve()
    {
        var name
            = OperatingSystem.IsWindows()
                ? "dotnet.exe"
                : "dotnet";

        if (Environment
                .GetEnvironmentVariable(
                    "DOTNET_ROOT") is
            {
                Length: > 0
            } root
                && File
                    .Exists(
                        Path
                            .Combine(
                                root,
                                name)))
        {
            return Path
                .Combine(
                    root,
                    name);
        }

        foreach (var folder in (Environment
            .GetEnvironmentVariable(
                "PATH")
            ?? "")
            .Split(
                Path.PathSeparator))
        {
            if (folder.Length > 0
                && File
                    .Exists(
                        Path
                            .Combine(
                                folder,
                                name)))
            {
                return Path
                    .Combine(
                        folder,
                        name);
            }
        }

        if (Environment.ProcessPath is { } processPath
            && string
                .Equals(
                    Path
                        .GetFileName(
                            processPath),
                    name,
                    StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        throw new InvalidOperationException(
            "the dotnet host was not found through DOTNET_ROOT or PATH");
    }
}
