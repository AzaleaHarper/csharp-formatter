using System.Diagnostics;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A directory walk skips the files git ignores: untracked scratch files in an ignored folder
/// are not csf's to format, and git could not give them back.
/// </summary>
public sealed class GitIgnoredWalkTests
    : IDisposable
{
    private readonly string _root;

    private readonly List<string> _warnings
        = [];

    public GitIgnoredWalkTests()
    {
        _root
            = Directory.CreateTempSubdirectory("csf-git-walk-")
                .FullName;
    }

    [Fact]
    public void A_Clone_In_A_Folder_The_Repository_Ignores_Is_Skipped_Whole()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "vendor/\n");

        var harvest
            = Write(
                orchard,
                "src/Harvest.cs");

        var clone
            = Repository("orchard/vendor/pruning");

        Write(
            clone,
            "Pruning.cs");

        Assert.Equal(
            [
                harvest,
            ],
            Walk(orchard));
    }

    [Fact]
    public void A_File_Named_On_The_Command_Line_Is_Taken_Though_Git_Ignores_It()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "scratch/\n");

        var scratch
            = Write(
                orchard,
                "scratch/Draft.cs");

        Assert.Equal(
            [
                scratch,
            ],
            Walk(scratch));
    }

    [Fact]
    public void A_Nested_Repository_Answers_For_Its_Own_Files()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "*.Scratch.cs\n");

        var clone
            = Repository("orchard/pruning");

        Write(
            clone,
            ".gitignore",
            "tmp/\n");

        var pruning
            = Write(
                clone,
                "Pruning.cs");

        // The repository around the clone ignores *.Scratch.cs, the clone does not.
        var clonesScratch
            = Write(
                clone,
                "Pruning.Scratch.cs");

        Write(
            clone,
            "tmp/Trial.cs");

        Write(
            orchard,
            "Harvest.Scratch.cs");

        Assert.Equal(
            new[]
            {
                pruning,
                clonesScratch,
            }
                .Order(),
            Walk(orchard)
                .Order());
    }

    [Fact]
    public void A_Path_In_A_Submodule_Is_Taken_By_The_Submodules_Own_Rules()
    {
        var orchard
            = Repository("orchard");

        var submodule
            = Submodule(
                "vendor/pruning",
                orchard);

        var pruning
            = Path.Combine(
                submodule,
                "Pruning.cs");

        var shears
            = Write(
                submodule,
                "tools/Shears.cs");

        var trial
            = Write(
                submodule,
                "tmp/Trial.cs");

        Assert.Equal(
            new[]
            {
                pruning,
                shears,
            }
                .Order(),
            Walk(submodule)
                .Order());

        Assert.Equal(
            [
                shears,
            ],
            Walk(
                Path.Combine(
                    submodule,
                    "tools")));

        Assert.Equal(
            [
                pruning,
            ],
            Walk(
                Path.Combine(
                    submodule,
                    "*.cs")));

        Assert.Equal(
            [
                trial,
            ],
            Walk(trial));

        Assert.Empty(_warnings);
    }

    [Fact]
    public void A_Repository_Git_Cannot_Read_Leaves_Every_File_Found_There_And_Says_So()
    {
        var orchard
            = Path.Combine(
                _root,
                "orchard");

        Write(
            orchard,
            ".git",
            "gitdir: "
                + Path.Combine(
                    _root,
                    "missing",
                    ".git")
                + "\n");

        Write(
            orchard,
            ".gitignore",
            "scratch/\n");

        var harvest
            = Write(
                orchard,
                "Harvest.cs");

        var scratch
            = Write(
                orchard,
                "scratch/Draft.cs");

        Assert.Equal(
            new[]
            {
                harvest,
                scratch,
            }
                .Order(),
            Walk(orchard)
                .Order());

        var warning
            = Assert.Single(_warnings);

        Assert.Contains(
            orchard,
            warning);
    }

    [Fact]
    public void A_Walk_Never_Enters_The_Git_Folder()
    {
        var orchard
            = Repository("orchard");

        var harvest
            = Write(
                orchard,
                "Harvest.cs");

        Write(
            orchard,
            ".git/hooks/Hook.cs");

        Assert.Equal(
            [
                harvest,
            ],
            Walk(orchard));
    }

    // Named, the clone is walked by its own rules, though the repository around it ignores its
    // folder; and a repository that ignores none of its files raises no warning.
    [Fact]
    public void A_Walk_Of_A_Clone_In_A_Folder_The_Repository_Ignores_Takes_Its_Files()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "vendor/\n");

        var clone
            = Repository("orchard/vendor/pruning");

        var pruning
            = Write(
                clone,
                "Pruning.cs");

        Assert.Equal(
            [
                pruning,
            ],
            Walk(clone));

        Assert.Empty(_warnings);
    }

    [Fact]
    public void A_Walk_Of_A_Folder_Git_Ignores_Takes_Its_Files()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "scratch/\n*.Draft.cs\n");

        var draft
            = Write(
                orchard,
                "scratch/Harvest.Draft.cs");

        var plan
            = Write(
                orchard,
                "scratch/Plan.cs");

        Assert.Equal(
            new[]
            {
                draft,
                plan,
            }
                .Order(),
            Walk(
                Path.Combine(
                    orchard,
                    "scratch"))
                .Order());
    }

    [Fact]
    public void A_Walk_Of_A_Subfolder_Skips_What_The_Repository_Ignores()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "src/generated/\n");

        var harvest
            = Write(
                orchard,
                "src/Harvest.cs");

        Write(
            orchard,
            "src/generated/Rows.cs");

        Assert.Equal(
            [
                harvest,
            ],
            Walk(
                Path.Combine(
                    orchard,
                    "src")));
    }

    [Fact]
    public void A_Walk_Skips_A_File_Git_Ignores()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "scratch/\n");

        var harvest
            = Write(
                orchard,
                "src/Harvest.cs");

        Write(
            orchard,
            "scratch/Draft.cs");

        Assert.Equal(
            [
                harvest,
            ],
            Walk(orchard));

        Assert.Empty(_warnings);
    }

    [Fact]
    public void A_Walk_Skips_A_Submodule_And_Every_Repository_In_It()
    {
        var orchard
            = Repository("orchard");

        var submodule
            = Submodule(
                "vendor/pruning",
                orchard);

        Write(
            Repository("orchard/vendor/pruning/clone"),
            "Clone.cs");

        var harvest
            = Write(
                orchard,
                "src/Harvest.cs");

        // Beside the submodule, a file of the repository's own and a clone it does not record.
        var vendored
            = Write(
                orchard,
                "vendor/Vendored.cs");

        var grafting
            = Write(
                Repository("orchard/vendor/grafting"),
                "Grafting.cs");

        string[] expected
            =
            [
                harvest,
                grafting,
                vendored,
            ];

        Assert.True(
            File.Exists(
                Path.Combine(
                    submodule,
                    "Pruning.cs")));

        foreach (var start in new[]
            {
                orchard,
                _root,
                Path.Combine(
                    orchard,
                    "**",
                    "*.cs"),
            })
        {
            Assert.Equal(
                expected.Order(),
                Walk(start)
                    .Where(
                        file => !file.StartsWith(
                            Path.Combine(
                                _root,
                                "library"),
                            StringComparison.Ordinal))
                    .Order());
        }

        Assert.Empty(_warnings);
    }

    // A repository with one tracked file and one ignored folder, `tmp`, added to `repository`
    // as a submodule.
    private string Submodule(
        string relative,
        string repository)
    {
        var library
            = Repository("library");

        Write(
            library,
            ".gitignore",
            "tmp/\n");

        Write(
            library,
            "Pruning.cs");

        Git(
            library,
            "add",
            ".");

        Commit(library);

        Git(
            repository,
            "-c",
            "protocol.file.allow=always",
            "submodule",
            "add",
            "--quiet",
            library,
            relative);

        return Path.GetFullPath(
            relative,
            repository);
    }

    private static void Commit(
        string repository)
        => Git(
            repository,
            "-c",
            "user.name=Orchard",
            "-c",
            "user.email=orchard@example.invalid",
            "commit",
            "--quiet",
            "-m",
            "plant");

    [Fact]
    public void A_Walk_Takes_A_File_Git_Tracks_Though_An_Ignore_Pattern_Matches_It()
    {
        var orchard
            = Repository("orchard");

        Write(
            orchard,
            ".gitignore",
            "*.Local.cs\n");

        var tracked
            = Write(
                orchard,
                "Settings.Local.cs");

        Write(
            orchard,
            "Untracked.Local.cs");

        Git(
            orchard,
            "add",
            "--force",
            "Settings.Local.cs");

        Assert.Equal(
            [
                tracked,
            ],
            Walk(orchard));
    }

    private string Repository(
        string relative)
    {
        var directory
            = Path.Combine(
                _root,
                relative);

        Directory.CreateDirectory(directory);

        Git(
            directory,
            "init",
            "--quiet");

        return directory;
    }

    private static string Write(
        string directory,
        string relative,
        string text = "namespace Orchard;\n")
    {
        // Full, so a relative path written with `/` compares as the walk spells it on Windows.
        var path
            = Path.GetFullPath(
                Path.Combine(
                    directory,
                    relative));

        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);

        File.WriteAllText(
            path,
            text);

        return path;
    }

    private List<string> Walk(
        string path)
        => FileDiscovery.Discover(
            [
                path,
            ],
            _warnings.Add)
            .ToList();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(
            _root,
            "*",
            SearchOption.AllDirectories))
        {
            File.SetAttributes(
                file,
                FileAttributes.Normal);
        }

        Directory.Delete(
            _root,
            recursive: true);
    }

    internal static void Git(
        string workingDirectory,
        params string[] arguments)
    {
        ProcessStartInfo processStartInfo
            = new("git")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                WorkingDirectory = workingDirectory,
            };

        foreach (var argument in arguments)
        {
            processStartInfo
                .ArgumentList
                .Add(argument);
        }

        using var process
            = Process.Start(processStartInfo)!;

        var standardError
            = process
                .StandardError
                .ReadToEndAsync();

        process
            .StandardOutput
            .ReadToEnd();

        process.WaitForExit();

        Assert.True(
            process.ExitCode == 0,
            $"git {string.Join(' ', arguments)}: {standardError.Result}");
    }
}
