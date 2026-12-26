using System.Diagnostics;
using System.Runtime.Versioning;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The two scripts the release workflow runs before it builds anything.
/// <c>scripts/release-notes.sh</c> writes a release's notes from the history: whether csf
/// formats differently than the release before, and the titles of the pull requests merged
/// since. <c>scripts/release-tag-check.sh</c> holds a tag to the version in the project file.
/// Each test makes a small repository of its own, with one pull request merged and then the
/// release v0.2.0, and runs a script at its top, as the workflow does.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class ReleaseScriptTests
    : IAsyncLifetime
{
    private const string InstallAndPin
        = "## Install and pin\n\n"
        + "Install this version with `scripts/install.sh "
        + "--version v0.3.0` (Linux, macOS) or "
        + "`.\\scripts\\install.ps1 -Version v0.3.0` (Windows).\n\n"
        + "A repository whose root `.editorconfig` holds "
        + "`csf_required_version = 0.3` is formatted by csf 0.3 "
        + "only: another version stops with exit code 3 and names "
        + "the install line (0.2.0 and earlier do not know the key and "
        + "format anyway). A csf built from source before the "
        + "release calls itself 0.3.0-dev and satisfies the same pin.\n";

    private const string ProjectFile
        = "src/Csf.Cli/Csf.Cli.csproj";

    // A script or git ends in well under a second; the limit only bounds a hang.
    private static readonly TimeSpan Limit
        = TimeSpan.FromMinutes(2);

    private int _pullRequests;

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-release-")
            .FullName;

    private string Repository
        => Path.Combine(
            _root,
            "repository");

    [LinuxFact]
    public async Task A_Prerelease_Goes_Back_To_The_Nearest_Tag_And_Carries_Its_Own_Name()
    {
        await MergeAsync(
            () => Write(
                Expected("Lamp"),
                "class Lamp {\n}\n"),
            "Before the first candidate");

        await GitAsync(
            "tag",
            "v0.3.0-rc1");

        await MergeAsync(
            () => Write(
                "two.txt",
                "2\n"),
            "After the first candidate");

        await GitAsync(
            "tag",
            "v0.3.0-rc2");

        var notes
            = await RunAsync(
                "release-notes.sh",
                "v0.3.0-rc2");

        Assert.StartsWith(
            "csf 0.3.0-rc2 formats as v0.3.0-rc1 did, as far as its tests "
                + "pin it: none of the 2 results pinned then has changed.\n\n"
                + "## Changes since v0.3.0-rc1\n\n"
                + "- After the first candidate\n\n"
                + "## Install and pin\n\n"
                + "Install this version with `scripts/install.sh "
                + "--version v0.3.0-rc2` (Linux, macOS)",
            notes.StandardOutput,
            StringComparison.Ordinal);

        Assert.Contains(
            "`csf_required_version = 0.3` is formatted by csf 0.3 only",
            notes.StandardOutput,
            StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task A_Rehearsal_Writes_The_Notes_The_Next_Tag_Would_Get()
    {
        Write(
            "notes.txt",
            "a change on main without a pull request\n");

        await CommitAsync("A commit without a pull request");

        await MergeAsync(
            () => Write(
                Expected("Lamp"),
                "class Lamp\n{\n\n}\n"),
            "Lamps keep their shade");

        await MergeAsync(
            () => Write(
                Expected("Post"),
                "class Post\n{\n}\n"),
            "List<T> stays whole, and a daemon's wait isn't csf's");

        var notes
            = await RunAsync("release-notes.sh");

        Assert.Equal(
            $"_Not a release: the notes a tag v0.3.0 on commit {(await GitAsync("rev-parse", "--short", "HEAD")).Trim()} would get._\n\n"
                + "**csf 0.3.0 formats differently than v0.2.0**: 1 of the 2 results its tests pinned then is another now. Format the repository once after updating.\n\n"
                + "## Changes since v0.2.0\n\n"
                + "- Lamps keep their shade\n"
                + "- List\\<T> stays whole, and a daemon's wait isn't csf's\n\n"
                + InstallAndPin,
            notes.StandardOutput);

        Assert.Equal(
            (0,
             ""),
            (notes.ExitCode,
             notes.StandardError));
    }

    [LinuxFact]
    public async Task A_Release_Goes_Back_To_The_Release_Before_Past_Its_Own_Prereleases()
    {
        await MergeAsync(
            () => Write(
                "one.txt",
                "1\n"),
            "Before the first candidate");

        await GitAsync(
            "tag",
            "v0.3.0-rc1");

        await MergeAsync(
            () => Write(
                "two.txt",
                "2\n"),
            "After the first candidate");

        // Annotated, as a release tag made by hand is.
        await GitAsync(
            "tag",
            "-a",
            "-m",
            "csf 0.3.0",
            "v0.3.0");

        var notes
            = await RunAsync(
                "release-notes.sh",
                "v0.3.0");

        Assert.Equal(
            "csf 0.3.0 formats as v0.2.0 did, as far as its tests pin "
                + "it: none of the 2 results pinned then has changed.\n\n"
                + "## Changes since v0.2.0\n\n"
                + "- Before the first candidate\n"
                + "- After the first candidate\n\n"
                + InstallAndPin,
            notes.StandardOutput);
    }

    [LinuxFact]
    public async Task A_Shallow_Clone_Is_Refused()
    {
        await MergeAsync(
            () => Write(
                "one.txt",
                "1\n"),
            "One more");

        var shallow
            = Path.Combine(
                _root,
                "shallow");

        await GitAsync(
            "clone",
            "-q",
            "--depth",
            "1",
            $"file://{Repository}",
            shallow);

        var notes
            = await RunAsync(
                "release-notes.sh",
                folder: shallow);

        Assert.Equal(
            (2,
             "",
             "release-notes: this is a shallow clone: fetch the whole history and the tags first\n"),
            (notes.ExitCode,
             notes.StandardOutput,
             notes.StandardError));
    }

    [LinuxFact]
    public async Task A_Squashed_Pull_Request_Is_Listed_And_A_Commit_Of_A_Branch_Is_Not()
    {
        Write(
            "notes.txt",
            "what a squashed pull request leaves on main\n");

        await CommitAsync("Shades are sorted (#7)");

        // The branch's own commit looks like a squashed pull request and is not on main's line;
        // the title ends in a number of its own and is listed once, whole.
        await MergeAsync(
            branchCommit: "A commit of the branch (#99)",
            change: () => Write(
                "one.txt",
                "1\n"),
            title: "Posts are counted (#3)");

        var notes
            = await RunAsync("release-notes.sh");

        Assert.Contains(
            "\n\n## Changes since v0.2.0\n\n- Shades are sorted\n- Posts are counted (#3)\n\n## Install and pin\n",
            notes.StandardOutput,
            StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task A_Tag_That_Is_No_Version_And_A_Commit_That_Is_Not_There_Are_Refused()
    {
        await GitAsync(
            "tag",
            "v0.3");

        var noVersion
            = await RunAsync(
                "release-notes.sh",
                "v0.3");

        Assert.Equal(
            (2,
             "",
             "release-notes: v0.3 is not v<major>.<minor>.<patch> or v<major>.<minor>.<patch>-<suffix>\n"),
            (noVersion.ExitCode,
             noVersion.StandardOutput,
             noVersion.StandardError));

        var notThere
            = await RunAsync(
                "release-notes.sh",
                "v0.9.0");

        Assert.Equal(
            (2,
             "",
             "release-notes: v0.9.0 is not a commit in this checkout\n"),
            (notThere.ExitCode,
             notThere.StandardOutput,
             notThere.StandardError));
    }

    public Task DisposeAsync()
    {
        Directory.Delete(
            _root,
            recursive: true);

        return Task.CompletedTask;
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Repository);

        await GitAsync(
            "init",
            "-q",
            "-b",
            "main");

        Write(
            ProjectFile,
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <Version>0.3.0-dev</Version>\n  </PropertyGroup>\n</Project>\n");

        await CommitAsync("The project file");

        await MergeAsync(
            () =>
            {
                Write(
                    Input("Lamp"),
                    "class Lamp{}\n");

                Write(
                    Expected("Lamp"),
                    "class Lamp\n{\n}\n");

                Write(
                    Input("Orchard"),
                    "class Orchard{}\n");

                Write(
                    Expected("Orchard"),
                    "class Orchard\n{\n}\n");
            },
            "What the release before already had");

        await GitAsync(
            "tag",
            "v0.2.0");
    }

    [LinuxFact]
    public async Task Results_That_Stayed_Say_So_Whatever_Else_Changed_In_The_Cases()
    {
        // A case more, a case less, and an input written another way: no result the release
        // before had is another one now.
        await MergeAsync(
            () =>
            {
                Write(
                    Expected("Post"),
                    "class Post\n{\n}\n");

                File.Delete(
                    Path.Combine(
                        Repository,
                        Expected("Orchard")));

                Write(
                    Input("Lamp"),
                    "class Lamp { }\n");
            },
            "A case more, a case less and another input");

        var notes
            = await RunAsync("release-notes.sh");

        Assert.Contains(
            "\n\ncsf 0.3.0 formats as v0.2.0 did, as far as its tests pin it: none of the 2 results pinned then has changed.\n\n",
            notes.StandardOutput,
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            "Format the repository once",
            notes.StandardOutput,
            StringComparison.Ordinal);
    }

    private static string Input(
        string name)
        => $"test/Csf.GoldenTests/Cases/{name}/input.cs";

    [LinuxFact]
    public async Task The_First_Release_Lists_Every_Pull_Request()
    {
        await GitAsync(
            "tag",
            "-d",
            "v0.2.0");

        await MergeAsync(
            () => Write(
                "one.txt",
                "1\n"),
            "One more");

        var notes
            = await RunAsync("release-notes.sh");

        Assert.EndsWith(
            " would get._\n\n"
                + "The first release.\n\n"
                + "## Changes\n\n"
                + "- What the release before already had\n"
                + "- One more\n\n"
                + InstallAndPin,
            notes.StandardOutput,
            StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task The_Tag_Check_Fails_A_Tag_For_Another_Version_And_Names_Both()
    {
        var minor
            = await RunAsync(
                "release-tag-check.sh",
                "v0.4.0");

        Assert.Equal(
            (1,
             "",
             "release-tag-check: the tag says 0.4.0 and "
                 + "src/Csf.Cli/Csf.Cli.csproj says 0.3.0-dev.\n"
                 + "release-tag-check: tag v0.3.0 instead, or move "
                 + "<Version> to 0.4.0-dev in a pull request first.\n"),
            (minor.ExitCode,
             minor.StandardOutput,
             minor.StandardError));

        // All three numbers count: a patch release is a version of its own.
        var patch
            = await RunAsync(
                "release-tag-check.sh",
                "v0.3.1-rc1");

        Assert.Equal(
            1,
            patch.ExitCode);

        Assert.StartsWith(
            "release-tag-check: the tag says 0.3.1 and src/Csf.Cli/Csf.Cli.csproj says 0.3.0-dev.\n",
            patch.StandardError,
            StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task The_Tag_Check_Passes_The_Project_Files_Version_And_Its_Prereleases()
    {
        foreach (var tag in (string[])[
            "v0.3.0",
            "v0.3.0-rc1",
        ])
        {
            var check
                = await RunAsync(
                    "release-tag-check.sh",
                    tag);

            Assert.Equal(
                (0,
                 $"release-tag-check: {tag} is the version in src/Csf.Cli/Csf.Cli.csproj (0.3.0-dev)\n",
                 ""),
                (check.ExitCode,
                 check.StandardOutput,
                 check.StandardError));
        }
    }

    [LinuxFact]
    public async Task The_Tag_Check_Refuses_A_Project_File_That_Names_No_Version()
    {
        Write(
            ProjectFile,
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n");

        var check
            = await RunAsync(
                "release-tag-check.sh",
                "v0.3.0");

        Assert.Equal(
            (2,
             "",
             "release-tag-check: no <Version> in src/Csf.Cli/Csf.Cli.csproj\n"),
            (check.ExitCode,
             check.StandardOutput,
             check.StandardError));
    }

    [LinuxFact]
    public async Task The_Tag_Check_Refuses_What_Is_No_Version_Tag()
    {
        foreach (var tag in (string[])[
            "0.3.0",
            "v0.3",
            "vX",
            "v0.3.0.1",
            "v0.3.0-",
        ])
        {
            var check
                = await RunAsync(
                    "release-tag-check.sh",
                    tag);

            Assert.Equal(
                (2,
                 "",
                 $"release-tag-check: {tag} is not v<major>.<minor>.<patch> or v<major>.<minor>.<patch>-<suffix>\n"),
                (check.ExitCode,
                 check.StandardOutput,
                 check.StandardError));
        }
    }

    // The scripts read <Version> with sed; this holds them to the project file as it is.
    [LinuxFact]
    public async Task The_Tag_Of_The_Version_This_Build_Reports_Passes_The_Check_In_This_Repository()
    {
        var (major,
             minor,
             patch)
            = await CsfProcess.VersionAsync(
                _root,
                _root);

        var check
            = await RunAsync(
                "release-tag-check.sh",
                $"v{major}.{minor}.{patch}",
                folder: RepositoryFolders.Root());

        Assert.True(
            check.ExitCode == 0,
            $"exit {check.ExitCode}\n{check.StandardOutput}{check.StandardError}");
    }

    [LinuxFact]
    public async Task Two_Changed_Results_Are_Counted()
    {
        await MergeAsync(
            () =>
            {
                Write(
                    Expected("Lamp"),
                    "class Lamp {\n}\n");

                Write(
                    Expected("Orchard"),
                    "class Orchard {\n}\n");
            },
            "Braces move");

        var notes
            = await RunAsync("release-notes.sh");

        Assert.Contains(
            "\n\n**csf 0.3.0 formats differently than v0.2.0**: 2 of the 2 results its tests pinned then are others now. Format the repository once after updating.\n\n",
            notes.StandardOutput,
            StringComparison.Ordinal);
    }

    // A pull request as the server merges it: the branch's commit, and a merge commit on main
    // whose subject names the title and the number.
    private async Task MergeAsync(
        Action change,
        string title,
        string branchCommit = "The work")
    {
        await GitAsync(
            "checkout",
            "-q",
            "-b",
            "work");

        change();

        await CommitAsync(branchCommit);

        await GitAsync(
            "checkout",
            "-q",
            "main");

        await GitAsync(
            "merge",
            "-q",
            "--no-ff",
            "-m",
            $"Merge pull request '{title}' (#{++_pullRequests}) from work into main",
            "work");

        await GitAsync(
            "branch",
            "-q",
            "-D",
            "work");
    }

    private static string Expected(
        string name)
        => $"test/Csf.GoldenTests/Cases/{name}/expected.cs";

    [LinuxFact]
    public async Task With_Nothing_Merged_Since_The_Release_Before_The_Notes_Say_So()
    {
        Write(
            "notes.txt",
            "a change on main without a pull request\n");

        await CommitAsync("A commit without a pull request");

        var notes
            = await RunAsync("release-notes.sh");

        Assert.Contains(
            "\n\n## Changes since v0.2.0\n\nNo pull request was merged.\n\n## Install and pin\n",
            notes.StandardOutput,
            StringComparison.Ordinal);
    }

    private void Write(
        string path,
        string text)
    {
        var file
            = Path.Combine(
                Repository,
                path);

        Directory.CreateDirectory(
            Path.GetDirectoryName(file)!);

        File.WriteAllText(
            file,
            text);
    }

    private async Task CommitAsync(
        string subject)
    {
        await GitAsync(
            "add",
            "-A");

        await GitAsync(
            "commit",
            "-q",
            "-m",
            subject);
    }

    private async Task<string> GitAsync(
        params string[] arguments)
    {
        var git
            = await StartAsync(
                arguments,
                "git",
                Repository);

        Assert.True(
            git.ExitCode == 0,
            $"git {string.Join(' ', arguments)}: exit {git.ExitCode}\n{git.StandardOutput}{git.StandardError}");

        return git.StandardOutput;
    }

    private Task<(int ExitCode, string StandardOutput, string StandardError)> RunAsync(
        string script,
        string? argument = null,
        string? folder = null)
        => StartAsync(
            argument is null
                ? [
                    Path.Combine(
                        RepositoryFolders.Scripts(),
                        script),
                ]
                : [
                    Path.Combine(
                        RepositoryFolders.Scripts(),
                        script),
                    argument,
                ],
            "bash",
            folder ?? Repository);

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> StartAsync(
        IReadOnlyList<string> arguments,
        string file,
        string folder)
    {
        ProcessStartInfo startInfo
            = new(file)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                WorkingDirectory = folder,
            };

        foreach (var argument in arguments)
        {
            startInfo
                .ArgumentList
                .Add(argument);
        }

        // The repository of a test is its own, whatever this test run is part of: a hook that
        // runs the tests sets GIT_DIR and GIT_INDEX_FILE, and git would then work on the
        // repository the hook belongs to. Nor does a user's or a machine's git configuration
        // reach it.
        foreach (var name in startInfo
            .Environment
            .Keys
            .Where(
                name => name.StartsWith(
                    "GIT_",
                    StringComparison.Ordinal))
            .ToList())
        {
            startInfo
                .Environment
                .Remove(name);
        }

        startInfo.Environment["GIT_CONFIG_GLOBAL"]
            = "/dev/null";

        startInfo.Environment["GIT_CONFIG_NOSYSTEM"]
            = "1";

        startInfo.Environment["GIT_AUTHOR_NAME"]
            = "release";

        startInfo.Environment["GIT_AUTHOR_EMAIL"]
            = "release@example.invalid";

        startInfo.Environment["GIT_COMMITTER_NAME"]
            = "release";

        startInfo.Environment["GIT_COMMITTER_EMAIL"]
            = "release@example.invalid";

        using var process
            = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"{file} did not start");

        var output
            = process
                .StandardOutput
                .ReadToEndAsync();

        var error
            = process
                .StandardError
                .ReadToEndAsync();

        try
        {
            await process
                .WaitForExitAsync()
                .WaitAsync(Limit);
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);

            throw;
        }

        return (process.ExitCode,
                await output,
                await error);
    }
}
