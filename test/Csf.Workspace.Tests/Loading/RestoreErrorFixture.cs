namespace Csf.Workspace.Tests.Loading;

/// <summary>
/// A project whose restore fails with NU1101 and no network: a NuGet.config that clears every
/// source and adds an empty folder, and a PackageReference nothing can satisfy.
/// </summary>
internal static class RestoreErrorFixture
{
    /// <summary>Writes the fixture under <paramref name="rootDirectory"/>; returns the project path.</summary>
    public static string Write(
        string rootDirectory)
    {
        var emptyFeed
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            rootDirectory,
                            "empty-feed"))
                .FullName;

        File
            .WriteAllText(
                Path
                    .Combine(
                        rootDirectory,
                        "NuGet.config"),
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="local" value="{emptyFeed}" />
                  </packageSources>
                </configuration>
                """);

        var appDirectory
            = Directory
                .CreateDirectory(
                    Path
                        .Combine(
                            rootDirectory,
                            "App"))
                .FullName;

        var projectPath
            = Path
                .Combine(
                    appDirectory,
                    "App.csproj");

        File
            .WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><PackageReference Include="No.Such.Package.Csf" Version="1.0.0" /></ItemGroup>
                </Project>
                """);

        File
            .WriteAllText(
                Path
                    .Combine(
                        appDirectory,
                        "Program.cs"),
                "class Program { static void Main() { } }");

        return projectPath;
    }
}
