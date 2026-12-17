using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A project that does not load soundly is reported, with its reason, whether or not the
/// parameter reorder is on. Until this the summary was produced only for a reorder run: a
/// repository with <c>csf_reorder_parameters = false</c> never learnt that a project had
/// failed to load and that <c>unused_private_member</c> was therefore off for the run, and
/// <c>--check</c> passed for the wrong reason.
/// </summary>
public sealed class DegradationSummaryProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-degradation-summary-")
            .FullName;

    public DegradationSummaryProcessTests()
        => Directory
            .CreateDirectory(
                RuntimeDirectory);

    private string RuntimeDirectory
        => Path
            .Combine(
                _root,
                "runtime");

    private string Work
        => Path
            .Combine(
                _root,
                "work");

    [Fact]
    public async Task A_Project_That_Does_Not_Load_Is_Reported_With_Parameter_Reorder_Off()
    {
        var path
            = WriteDegradedProject(
                reorderParameters: false);

        var run
            = await CheckAsync(
                path);

        Assert
            .Contains(
                "csf: 1 project(s) degraded/failed; unused_private_member off: App (",
                run
                    .StandardError);
    }

    [Fact]
    public async Task A_Project_That_Does_Not_Load_Is_Reported_With_Parameter_Reorder_On()
    {
        var path
            = WriteDegradedProject(
                reorderParameters: true);

        var run
            = await CheckAsync(
                path);

        Assert
            .Contains(
                "csf: 1 project(s) degraded/failed; reorder limited to the sound set, unused_private_member off: App (",
                run
                    .StandardError);
    }

    // A restored project (fresh obj/project.assets.json, a .git marker for the repository
    // root) whose ProjectReference names a project that does not exist: the loader Degrades
    // it. The .editorconfig turns the parameter reorder on or off for the run.
    private string WriteDegradedProject(
        bool reorderParameters)
    {
        Directory
            .CreateDirectory(
                Work);

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        Work,
                        ".git"));

        var projectPath
            = Path
                .Combine(
                    Work,
                    "App.csproj");

        File
            .WriteAllText(
                projectPath,
                """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net9.0</TargetFramework>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="..\Missing\Missing.csproj" />
                  </ItemGroup>
                </Project>
                """);

        File
            .WriteAllText(
                Path
                    .Combine(
                        Work,
                        ".editorconfig"),
                $"root = true\n[*.cs]\ncsf_reorder_parameters = {(reorderParameters ? "true" : "false")}\n");

        var assetsPath
            = Path
                .Combine(
                    Directory
                        .CreateDirectory(
                            Path
                                .Combine(
                                    Work,
                                    "obj"))
                        .FullName,
                    "project.assets.json");

        File
            .WriteAllText(
                assetsPath,
                """{ "targets": { "net9.0": {} }, "libraries": {}, "packageFolders": {} }""");

        File
            .SetLastWriteTimeUtc(
                assetsPath,
                File
                    .GetLastWriteTimeUtc(
                        projectPath)
                    .AddMinutes(
                        1));

        var path
            = Path
                .Combine(
                    Work,
                    "C.cs");

        File
            .WriteAllText(
                path,
                "namespace N;\n\npublic class C\n{\n    public int F() => 1;\n}\n");

        return path;
    }

    private async Task<CsfRun> CheckAsync(
        string path)
        => await CsfProcess
            .RunAsync(
                Work,
                [
                    "--no-daemon",
                    "--check",
                    path
                ],
                RuntimeDirectory);

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);
}
