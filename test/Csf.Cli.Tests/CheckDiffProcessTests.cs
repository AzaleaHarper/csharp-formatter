using System.Text.RegularExpressions;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>csf --check --diff</c> as a user runs it: under each <c>would format:</c> line the lines
/// that would change, as git writes a diff, for every way csf is given its files; where a
/// diff is cut; and that a check with nothing to report, and a file, stay as they are. Every
/// run here is in csf's own process; the same run through the background server is in
/// <see cref="DaemonParityTests"/>.
/// </summary>
public sealed partial class CheckDiffProcessTests
    : IDisposable
{
    // The members of the class the tests write, in the order csf keeps them in.
    private static readonly string[] Members
        =
        [
            "Alpha",
            "Beta",
            "Delta",
            "Epsilon",
            "Gamma",
            "Kappa",
            "Lambda",
            "Omega",
            "Sigma",
            "Theta",
        ];

    private readonly TempGitRepository _repository
        = new();

    private readonly string _runtimeDirectory
        = Directory.CreateTempSubdirectory("csf-diff-rt-")
            .FullName;

    [Fact]
    public async Task A_Check_That_Finds_Nothing_Prints_Nothing_And_Exits_0()
    {
        _repository.Write(
            "Thing.cs",
            Source());

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "Thing.cs");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.Equal(
            "",
            $"{run.StandardOutput}{run.StandardError}");
    }

    [Fact]
    public async Task A_Crlf_File_Shows_The_Same_Lines_As_Its_Lf_Twin()
    {
        _repository.Write(
            "Unix.cs",
            Source(misspaced: "Gamma"));

        _repository.Write(
            "Windows.cs",
            Source(misspaced: "Gamma")
                .Replace(
                    "\n",
                    "\r\n"));

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "Unix.cs",
                "Windows.cs");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        // One removed and one added line each: not every line of the CRLF file.
        Assert.Equal(
            new[]
            {
                GammaBlock("Unix.cs"),
                GammaBlock("Windows.cs"),
            },
            Blocks(run));

        Assert.EndsWith(
            "\n2 would change\n",
            run.StandardOutput,
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            '\r',
            run.StandardOutput);

        Assert.Contains(
            "\r\n",
            File.ReadAllText(
                _repository.Path("Windows.cs")),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Diff_Past_The_Limit_For_A_File_Is_Cut_And_Says_How_Many_Lines_It_Leaves_Out()
    {
        _repository.Write(
            "Big.cs",
            BigSource());

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "Big.cs");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        var lines
            = Lines(run.StandardOutput);

        // The file's line, the three header lines, the 200 lines of diff, the notice and the
        // run's count. The whole diff is one hunk of 603 lines: its header, the file's 452
        // lines and the 150 lines that take the place of the misspaced ones.
        Assert.Equal(
            1
                + 3
                + 200
                + 1
                + 1,
            lines.Length);

        Assert.Equal(
            "would format: Big.cs",
            lines[0]);

        Assert.Equal(
            "@@ -1,452 +1,452 @@",
            lines[4]);

        Assert.Equal(
            ("csf: diff cut here; 403 more lines are not shown (at most 200 lines per file)",
             "1 would change"),
            (lines[^2],
             lines[^1]));
    }

    [Fact]
    public async Task A_File_In_A_Sub_Folder_Is_Named_From_The_Folder_Csf_Runs_In()
    {
        _repository.Write(
            "src/App/Thing.cs",
            Source(misspaced: "Gamma"));

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "src");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Equal(
            $"{GammaBlock("src/App/Thing.cs")}1 would change\n",
            run.StandardOutput);
    }

    [Fact]
    public async Task A_File_Without_A_Final_Newline_Shows_It_In_Gits_Words()
    {
        _repository.Write(
            "Thing.cs",
            Source()
                .TrimEnd('\n'));

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "Thing.cs");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Equal(
            "would format: Thing.cs\n"
                + "diff --git a/Thing.cs b/Thing.cs\n"
                + "--- a/Thing.cs\n"
                + "+++ b/Thing.cs\n"
                + "@@ -29,4 +29,4 @@\n"
                + " \n"
                + "     public int Theta()\n"
                + "         => 9;\n"
                + "-}\n"
                + "\\ No newline at end of file\n"
                + "+}\n"
                + "1 would change\n",
            run.StandardOutput);
    }

    [Fact]
    public async Task A_Run_Prints_At_Most_Its_Limit_Of_Diff_Lines_And_Counts_The_Files_Left_Out()
    {
        // Eleven files that each have more than a file's 200 lines to show: ten use the run's
        // 2000 lines up, whichever ten csf finishes first.
        for (var file = 0;
             file < 11;
             file++)
        {
            _repository.Write(
                $"Big{file}.cs",
                BigSource());
        }

        var run
            = await RunAsync(
                "--check",
                "--diff",
                ".");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        var lines
            = Lines(run.StandardOutput);

        Assert.Equal(
            11,
            lines.Count(
                line => line.StartsWith(
                    "would format: ",
                    StringComparison.Ordinal)));

        Assert.Equal(
            10,
            lines.Count(
                line => line.StartsWith(
                    "diff --git ",
                    StringComparison.Ordinal)));

        Assert.Equal(
            10,
            lines.Count(
                line => line
                    == "csf: diff cut here; 403 more lines are not shown (at most 200 lines per file)"));

        // The notice of what is left out comes before the run's count, its last line.
        Assert.Equal(
            ("csf: the diff of 1 more file is not shown (at most 2000 lines per run)",
             "11 would change"),
            (lines[^2],
             lines[^1]));

        // Eleven file lines, ten diffs of three header lines, 200 lines and a notice, and
        // the run's last two lines.
        Assert.Equal(
            11
                + 10
                    * (3
                        + 200
                        + 1)
                + 2,
            lines.Length);
    }

    // A class of 150 members that are all misspaced: every third line of its 452 would
    // change, so its diff is one hunk, longer than a file's limit.
    private static string BigSource()
        => "public class Big\n{\n"
        + string.Join(
            "\n",
            Enumerable.Range(
                0,
                150)
                .Select(
                    number => $"    public   int Member{number:D3}()\n        => {number};\n"))
        + "}\n";

    private static string[] Lines(
        string text)
        => text.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public async Task Diff_Without_Check_Is_Refused_And_Nothing_Is_Written()
    {
        _repository.Write(
            "Thing.cs",
            Source(misspaced: "Gamma"));

        var run
            = await RunAsync(
                "--diff",
                "Thing.cs");

        Assert.True(
            run.ExitCode == 3,
            run.ToString());

        Assert.Equal(
            "--diff needs --check: it prints what a check would change, and a run without --check writes the files\n",
            run.StandardError);

        Assert.Equal(
            "",
            run.StandardOutput);

        Assert.Equal(
            Source(misspaced: "Gamma"),
            File.ReadAllText(
                _repository.Path("Thing.cs")));
    }

    public void Dispose()
    {
        _repository.Dispose();

        Directory.Delete(
            _runtimeDirectory,
            recursive: true);
    }

    [Fact]
    public async Task One_Changed_Line_Is_Printed_With_Its_Context_Under_The_Files_Line()
    {
        _repository.Write(
            "Thing.cs",
            Source(misspaced: "Gamma"));

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "Thing.cs");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Equal(
            $"{GammaBlock("Thing.cs")}1 would change\n",
            run.StandardOutput);

        Assert.Equal(
            "",
            run.StandardError);

        // A check writes nothing, with a diff as without.
        Assert.Equal(
            Source(misspaced: "Gamma"),
            File.ReadAllText(
                _repository.Path("Thing.cs")));
    }

    [Fact]
    public async Task Several_Files_Each_Have_Their_Diff_Under_Their_Own_Line()
    {
        _repository.Write(
            "First.cs",
            Source(misspaced: "Gamma"));

        _repository.Write(
            "Second.cs",
            Source(misspaced: "Alpha"));

        _repository.Write(
            "Third.cs",
            Source(
                misspaced: [
                    "Beta",
                    "Theta",
                ]));

        _repository.Write(
            "Untouched.cs",
            Source());

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "First.cs",
                "Second.cs",
                "Third.cs",
                "Untouched.cs");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        // The files are checked side by side and reported as each is done, so the order of
        // the blocks is free; the lines of each block stay together.
        Assert.Equal(
            new[]
            {
                GammaBlock("First.cs"),
                "would format: Second.cs\n"
                    + "diff --git a/Second.cs b/Second.cs\n"
                    + "--- a/Second.cs\n"
                    + "+++ b/Second.cs\n"
                    + "@@ -1,6 +1,6 @@\n"
                    + " public class Thing\n"
                    + " {\n"
                    + "-    public   int Alpha()\n"
                    + "+    public int Alpha()\n"
                    + "         => 0;\n"
                    + " \n"
                    + "     public int Beta()\n",
                "would format: Third.cs\n"
                    + "diff --git a/Third.cs b/Third.cs\n"
                    + "--- a/Third.cs\n"
                    + "+++ b/Third.cs\n"
                    + "@@ -3,7 +3,7 @@\n"
                    + "     public int Alpha()\n"
                    + "         => 0;\n"
                    + " \n"
                    + "-    public   int Beta()\n"
                    + "+    public int Beta()\n"
                    + "         => 1;\n"
                    + " \n"
                    + "     public int Delta()\n"
                    + "@@ -27,6 +27,6 @@\n"
                    + "     public int Sigma()\n"
                    + "         => 8;\n"
                    + " \n"
                    + "-    public   int Theta()\n"
                    + "+    public int Theta()\n"
                    + "         => 9;\n"
                    + " }\n",
            },
            Blocks(run));

        // Untouched.cs is not counted: three of the four files would change.
        Assert.EndsWith(
            "\n3 would change\n",
            run.StandardOutput,
            StringComparison.Ordinal);
    }

    // What the run printed before its closing count, cut at each `would format:` line and
    // put in the order of the file names.
    private static string[] Blocks(
        CsfRun run)
        => ClosingCount()
            .Replace(
                run.StandardOutput,
                "")
            .Split(
                "would format: ",
                StringSplitOptions.RemoveEmptyEntries)
            .Select(block => $"would format: {block}")
            .Order(StringComparer.Ordinal)
            .ToArray();

    // The run's last line: what would change, and what csf refused.
    [GeneratedRegex(@"(?<=\n)\d+ would change(, \d+ refused)?\n\z")]
    private static partial Regex ClosingCount();

    [Fact]
    public async Task Standard_Input_Gets_The_Diff_Alone_And_Nothing_When_It_Is_Formatted()
    {
        var changed
            = await CsfProcess.RunAsync(
                _repository.Root,
                [
                    "--no-daemon",
                    "--stdin",
                    "--check",
                    "--diff",
                    "Thing.cs",
                ],
                _runtimeDirectory,
                standardInput: Source(misspaced: "Gamma"));

        Assert.True(
            changed.ExitCode == 1,
            changed.ToString());

        // No `would format:` line: a check of standard input prints no other line.
        Assert.Equal(
            GammaDiff("Thing.cs"),
            changed.StandardOutput);

        var formatted
            = await CsfProcess.RunAsync(
                _repository.Root,
                [
                    "--no-daemon",
                    "--stdin",
                    "--check",
                    "--diff",
                    "Thing.cs",
                ],
                _runtimeDirectory,
                standardInput: Source());

        Assert.True(
            formatted.ExitCode == 0,
            formatted.ToString());

        Assert.Equal(
            "",
            $"{formatted.StandardOutput}{formatted.StandardError}");
    }

    [Fact]
    public async Task The_Files_Changed_Since_A_Revision_Get_Their_Diff()
    {
        _repository.Write(
            "Thing.cs",
            Source());

        _repository.Write(
            "Other.cs",
            Source(misspaced: "Alpha"));

        _repository.Stage(".");

        _repository.Commit("base");

        _repository.Write(
            "Thing.cs",
            Source(misspaced: "Gamma"));

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "--since",
                "HEAD");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        // Other.cs would change too, but not since the revision.
        Assert.Equal(
            $"{GammaBlock("Thing.cs")}1 would change\n",
            run.StandardOutput);
    }

    [Fact]
    public async Task The_Printed_Diff_Applied_With_Git_Gives_What_Csf_Would_Write()
    {
        _repository.Write(
            "Thing.cs",
            Source(
                misspaced: [
                    "Alpha",
                    "Gamma",
                    "Theta",
                ]));

        _repository.Write(
            "src/No End.cs",
            Source(misspaced: "Kappa")
                .TrimEnd('\n'));

        var check
            = await CsfProcess.RunBytesAsync(
                _repository.Root,
                [
                    "--no-daemon",
                    "--check",
                    "--diff",
                    ".",
                ],
                _runtimeDirectory,
                standardInput: []);

        Assert.True(
            check.ExitCode == 1,
            check.StandardError);

        // The bytes csf wrote: a diff whose lines end in CRLF does not apply to an LF file.
        // git reads the diffs and passes over the `would format:` lines between them.
        var patch
            = Path.Combine(
                _runtimeDirectory,
                "check.patch");

        await File.WriteAllBytesAsync(
            patch,
            check.StandardOutput);

        _repository.Git(
            "apply",
            patch);

        var afterwards
            = await RunAsync(
                "--check",
                "--diff",
                ".");

        Assert.True(
            afterwards.ExitCode == 0,
            afterwards.ToString());

        Assert.Equal(
            "",
            afterwards.StandardOutput);
    }

    [Fact]
    public async Task The_Staged_Files_Get_Their_Diff()
    {
        _repository.Write(
            "Thing.cs",
            Source(misspaced: "Gamma"));

        _repository.Write(
            "Unstaged.cs",
            Source(misspaced: "Alpha"));

        _repository.Stage("Thing.cs");

        var run
            = await RunAsync(
                "--check",
                "--diff",
                "--staged");

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        Assert.Equal(
            $"{GammaBlock("Thing.cs")}1 would change\n",
            run.StandardOutput);
    }

    // A class csf leaves as it is, but for the members named: each has two spaces too many
    // in its first line, which is the one line of it that would change.
    private static string Source(
        params string[] misspaced)
        => "public class Thing\n{\n"
        + string.Join(
            "\n",
            Members.Select(
                (member,
                 index) => $"    public {(misspaced.Contains(member) ? "  " : "")}int {member}()\n        => {index};\n"))
        + "}\n";

    private Task<CsfRun> RunAsync(
        params string[] arguments)
        => CsfProcess.RunAsync(
            _repository.Root,
            [
                "--no-daemon",
                ..arguments,
            ],
            _runtimeDirectory);

    // What csf prints for the file `name` when its one misspaced member is Gamma: the file's
    // line and its diff.
    private static string GammaBlock(
        string name)
        => $"would format: {name}\n{GammaDiff(name)}";

    private static string GammaDiff(
        string name)
        => $"diff --git a/{name} b/{name}\n"
        + $"--- a/{name}\n"
        + $"+++ b/{name}\n"
        + "@@ -12,7 +12,7 @@\n"
        + "     public int Epsilon()\n"
        + "         => 3;\n"
        + " \n"
        + "-    public   int Gamma()\n"
        + "+    public int Gamma()\n"
        + "         => 4;\n"
        + " \n"
        + "     public int Kappa()\n";
}
