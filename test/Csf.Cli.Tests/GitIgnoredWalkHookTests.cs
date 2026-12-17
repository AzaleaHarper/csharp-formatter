using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A git hook exports the variables that name its repository (a pre-commit hook running csf
/// passes on <c>GIT_DIR</c> and <c>GIT_INDEX_FILE</c>). The walk's git must still read the
/// repository each file is in. The variables are process-wide, hence the collection that
/// runs alone.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class GitIgnoredWalkHookTests
    : IDisposable
{
    private static readonly string[] HookVariables =
    [
        "GIT_DIR",
        "GIT_INDEX_FILE",
        "GIT_WORK_TREE",
    ];

    private readonly string _root;

    public GitIgnoredWalkHookTests()
    {
        _root
            = Directory
                .CreateTempSubdirectory(
                    "csf-git-hook-")
                .FullName;
    }

    [Fact]
    public void A_Hooks_Repository_Variables_Do_Not_Turn_The_Walk_To_Another_Repository()
    {
        var orchard
            = Path
                .Combine(
                    _root,
                    "orchard");

        var hooked
            = Path
                .Combine(
                    _root,
                    "hooked");

        foreach (var repository in new[]
            {
                orchard,
                hooked,
            })
        {
            Directory
                .CreateDirectory(
                    repository);

            GitIgnoredWalkTests
                .Git(
                    repository,
                    "init",
                    "--quiet");
        }

        // A rule only this repository's own store holds: read through another repository,
        // it is not there.
        File
            .WriteAllText(
                Path
                    .Combine(
                        orchard,
                        ".git",
                        "info",
                        "exclude"),
                "scratch/\n");

        var harvest
            = Path
                .Combine(
                    orchard,
                    "Harvest.cs");

        File
            .WriteAllText(
                harvest,
                "namespace Orchard;\n");

        Directory
            .CreateDirectory(
                Path
                    .Combine(
                        orchard,
                        "scratch"));

        File
            .WriteAllText(
                Path
                    .Combine(
                        orchard,
                        "scratch",
                        "Draft.cs"),
                "namespace Orchard;\n");

        var saved
            = HookVariables
                .ToDictionary(
                    variable => variable,
                    Environment.GetEnvironmentVariable);

        List<string> warnings
            = [];

        List<string> found;

        try
        {
            Environment
                .SetEnvironmentVariable(
                    "GIT_DIR",
                    Path
                        .Combine(
                            hooked,
                            ".git"));

            Environment
                .SetEnvironmentVariable(
                    "GIT_INDEX_FILE",
                    Path
                        .Combine(
                            hooked,
                            ".git",
                            "index"));

            Environment
                .SetEnvironmentVariable(
                    "GIT_WORK_TREE",
                    hooked);

            found
                = FileDiscovery
                    .Discover(
                        [
                            orchard
                        ],
                        warnings
                            .Add)
                    .ToList();
        }
        finally
        {
            foreach (var (variable, value) in saved)
            {
                Environment
                    .SetEnvironmentVariable(
                        variable,
                        value);
            }
        }

        Assert
            .Equal(
                [
                    harvest
                ],
                found);

        Assert
            .Empty(
                warnings);
    }

    public void Dispose()
    {
        foreach (var file in Directory
            .EnumerateFiles(
                _root,
                "*",
                SearchOption.AllDirectories))
        {
            File
                .SetAttributes(
                    file,
                    FileAttributes.Normal);
        }

        Directory
            .Delete(
                _root,
                recursive: true);
    }
}
