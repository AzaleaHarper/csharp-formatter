using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// What a run prints about its files, as a user sees it: each file named the way the path
/// that chose it was typed, an error with its line where it has one and its path once, and a
/// last line that counts what changed and what csf refused. Every run here is in csf's own
/// process; the same lines through the background server are in
/// <see cref="DaemonParityTests"/>.
/// </summary>
public sealed class RunOutputProcessTests
    : IDisposable
{
    // The syntax error is at line 3, column 27: the `;` where an operand should stand.
    private const string Broken
        = "public class Broken\n{\n    public int F() => 1 + ;\n}\n";

    private const string BrokenLine
        = "Broken.cs:3:27: parse error: CS1525: Invalid expression term ';'";

    private const string Fine
        = "public class Fine\n{\n    public int F()\n        => 1;\n}\n";

    // Two spaces too many in one line: csf would change that line and no other.
    private const string Misspaced
        = "public class Good\n{\n    public   int F()\n        => 1;\n}\n";

    // One file under an absolute path (the copy's folder, shown as <copy>) and one under a
    // relative path.
    private static readonly string[] OneInFullAndOneFromTheFolder
        =
        [
            "would format: <copy>/test/Good.cs",
            "would format: src/Good.cs",
        ];

    private readonly TempGitRepository _repository
        = new();

    private readonly string _runtimeDirectory
        = Directory.CreateTempSubdirectory("csf-output-rt-")
            .FullName;

    [Fact]
    public async Task A_Check_Counts_What_Would_Change_And_What_It_Refused()
    {
        WriteTheThree();

        var run
            = await RunAsync(
                "--check",
                ".");

        Assert.Equal(
            (2,
             "would format: Good.cs\n1 would change, 1 refused\n",
             $"error: {BrokenLine}\n"),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));
    }

    // The comment between two modifiers is one csf's modifier order cannot keep today, so the
    // rewriters' own check refuses the file. Should csf learn to keep it, this test needs
    // another comment a rewriter drops, or goes: RefusalTests holds the wording without one.
    [Fact]
    public async Task A_Comment_A_Rewriter_Would_Drop_Is_Named_With_Its_Line_And_The_File_Stays()
    {
        const string Calc
            = "public class Calc\n{\n    static /* keep */ public int Twice(int x)\n        => x * 2;\n}\n";

        _repository.Write(
            "Calc.cs",
            Calc);

        var run
            = await RunAsync("Calc.cs");

        Assert.Equal(
            (2,
             "1 refused\n",
             "error: Calc.cs:3: csf cannot place the comment \"/* keep */\" (ModifierOrderRewriter would drop it); file left as it is\n"),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));

        Assert.Equal(
            Calc,
            File.ReadAllText(
                _repository.Path("Calc.cs")));
    }

    [Fact]
    public async Task A_File_Csf_Warns_About_Is_Named_As_It_Was_Typed()
    {
        _repository.Write(
            "src/Mixed.cs",
            "public class Mixed\r\n{\n}\n");

        var run
            = await RunAsync("src");

        Assert.True(
            run.ExitCode == 0,
            run.ToString());

        Assert.StartsWith(
            "warning: src/Mixed.cs: left unchanged: the file mixes line endings",
            run.StandardError,
            StringComparison.Ordinal);

        Assert.Equal(
            "",
            run.StandardOutput);
    }

    [Fact]
    public async Task A_Format_Run_Counts_What_It_Changed_And_What_It_Refused()
    {
        WriteTheThree();

        var run
            = await RunAsync(".");

        Assert.Equal(
            (2,
             "formatted: Good.cs\n1 changed, 1 refused\n",
             $"error: {BrokenLine}\n"),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));

        // The refused file is as it was.
        Assert.Equal(
            Broken,
            File.ReadAllText(
                _repository.Path("Broken.cs")));
    }

    // A file csf would change, one it would leave and one it cannot parse.
    private void WriteTheThree()
    {
        _repository.Write(
            "Good.cs",
            Misspaced);

        _repository.Write(
            "Fine.cs",
            Fine);

        _repository.Write(
            "Broken.cs",
            Broken);
    }

    [Fact]
    public async Task A_Path_Above_The_Folder_Csf_Runs_In_Keeps_Its_Dots()
    {
        _repository.Write(
            "src/Keep.cs",
            Fine);

        _repository.Write(
            "test/Good.cs",
            Misspaced);

        var run
            = await CsfProcess.RunAsync(
                _repository.Path("src"),
                [
                    "--no-daemon",
                    "--check",
                    "../test",
                ],
                _runtimeDirectory);

        Assert.Equal(
            (1,
             "would format: ../test/Good.cs\n1 would change\n",
             ""),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));
    }

    [Fact]
    public async Task A_Run_With_Nothing_To_Report_Prints_No_Count()
    {
        _repository.Write(
            "Fine.cs",
            Fine);

        var formatRun
            = await RunAsync("Fine.cs");

        var check
            = await RunAsync(
                "--check",
                "Fine.cs");

        Assert.Equal(
            (0,
             "",
             0,
             ""),
            (formatRun.ExitCode,
             $"{formatRun.StandardOutput}{formatRun.StandardError}",
             check.ExitCode,
             $"{check.StandardOutput}{check.StandardError}"));
    }

    [Fact]
    public async Task A_Syntax_Error_Names_Its_Path_Once_With_The_Line_And_The_Column()
    {
        _repository.Write(
            "Broken.cs",
            Broken);

        var relative
            = await RunAsync(
                "--check",
                "Broken.cs");

        var absolute
            = await RunAsync(
                "--check",
                _repository.Path("Broken.cs"));

        // The absolute path is the copy's own folder, which the helper shows as <copy>.
        Assert.Equal(
            (2,
             "1 refused\n",
             $"error: {BrokenLine}\n",
             2,
             "1 refused\n",
             $"error: <copy>/{BrokenLine}\n"),
            (relative.ExitCode,
             relative.StandardOutput,
             relative.StandardError,
             absolute.ExitCode,
             absolute.StandardOutput,
             absolute.StandardError));
    }

    public void Dispose()
    {
        _repository.Dispose();

        Directory.Delete(
            _runtimeDirectory,
            recursive: true);
    }

    [Fact]
    public async Task Each_File_Is_Named_As_The_Path_That_Chose_It_Was_Typed()
    {
        _repository.Write(
            "src/Good.cs",
            Misspaced);

        _repository.Write(
            "test/Good.cs",
            Misspaced);

        // One folder as a relative path and one as an absolute path, in one run.
        var run
            = await RunAsync(
                "--check",
                "src",
                _repository.Path("test"));

        Assert.True(
            run.ExitCode == 1,
            run.ToString());

        var lines
            = run
                .StandardOutput
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries);

        // The two files are checked side by side, so their lines come in either order; the
        // count is the run's last line.
        Assert.Equal(
            OneInFullAndOneFromTheFolder,
            lines[..^1].Order(StringComparer.Ordinal));

        Assert.Equal(
            "2 would change",
            lines[^1]);
    }

    private Task<CsfRun> RunAsync(
        params string[] arguments)
        => CsfProcess.RunAsync(
            _repository.Root,
            [
                "--no-daemon",
                ..arguments,
            ],
            _runtimeDirectory);

    [Fact]
    public async Task Standard_Input_Gets_The_Text_Alone_Without_A_Count()
    {
        var run
            = await CsfProcess.RunAsync(
                _repository.Root,
                [
                    "--no-daemon",
                    "--stdin",
                    "Good.cs",
                ],
                _runtimeDirectory,
                standardInput: Misspaced);

        Assert.Equal(
            (0,
             Misspaced.Replace(
                 "public   int",
                 "public int"),
             ""),
            (run.ExitCode,
             run.StandardOutput,
             run.StandardError));
    }
}
