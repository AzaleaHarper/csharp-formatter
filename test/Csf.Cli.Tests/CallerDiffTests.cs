using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// The diff <c>csf --check --diff</c> prints for a caller a parameter reorder would rewrite
/// outside the files given. Such a caller is not formatted, so the run reads it when it
/// reports it.
/// </summary>
public sealed class CallerDiffTests
    : IDisposable
{
    private const string Rewritten
        = "class Use\n{\n    int Run() => Calc.Sub(2, 1);\n}\n";

    private const string Written
        = "class Use\n{\n    int Run() => Calc.Sub(1, 2);\n}\n";

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-caller-diff-")
            .FullName;

    static CallerDiffTests()
        => RunConsole.Install();

    [Fact]
    public async Task A_Caller_Is_Compared_With_The_File_As_It_Is()
    {
        var path
            = Path.Combine(
                _root,
                "Use.cs");

        File.WriteAllText(
            path,
            Written);

        var (block,
             error)
            = await CallerDiffAsync(
                new DiffBudget(),
                path);

        Assert.Equal(
            "",
            error);

        Assert.EndsWith(
            "@@ -1,4 +1,4 @@\n class Use\n {\n-    int Run() => Calc.Sub(1, 2);\n+    int Run() => Calc.Sub(2, 1);\n }\n",
            block,
            StringComparison.Ordinal);
    }

    // The pre-pass read the caller a moment ago; a file that is gone by now must not end
    // the run.
    [Fact]
    public async Task A_Caller_That_Cannot_Be_Read_Any_More_Gets_A_Warning_And_No_Diff()
    {
        var path
            = Path.Combine(
                _root,
                "Gone.cs");

        DiffBudget diffBudget
            = new();

        var (block,
             error)
            = await CallerDiffAsync(
                diffBudget,
                path);

        Assert.Equal(
            "",
            block);

        Assert.StartsWith(
            $"warning: {path}: no diff, the file could not be read: ",
            error,
            StringComparison.Ordinal);

        Assert.Single(
            error.Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries));

        // The run's limit left nothing out, so the run's last line does not count this file.
        Assert.Null(diffBudget.ClosingNotice());
    }

    private static async Task<(string Block, string Error)> CallerDiffAsync(
        DiffBudget diffBudget,
        string path)
    {
        StringWriter error
            = new();

        StringWriter output
            = new();

        string block;

        using (RunConsole.Use(
            error,
            output))
        {
            block
                = await RunReport.CallerDiffAsync(
                    diffBudget,
                    path,
                    path,
                    Rewritten);
        }

        return (block.ReplaceLineEndings("\n"),
                error
                    .ToString()
                    .ReplaceLineEndings("\n"));
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);
}
