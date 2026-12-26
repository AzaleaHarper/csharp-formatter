using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run that refuses a file over a comment says which comment and where: the line is the
/// comment's in the file the user has, also where csf's member order would have moved it.
/// The loss is made through <see cref="RoundTripCheck.LostCommentForTesting"/>, which takes
/// the comment out of csf's output before the check, so no test here leans on a comment csf
/// cannot place today.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class RefusalRunTests
    : IDisposable
{
    private const string Comment
        = "// whole cents only";

    // In csf's member order already; the comment is on line 5.
    private const string Ordered
        = "public class Money\n"
        + "{\n"
        + "    public Money(long cents)\n"
        + "    {\n"
        + "        // whole cents only\n"
        + "        Cents   = cents;\n"
        + "    }\n"
        + "\n"
        + "    public long Cents { get; }\n"
        + "}\n";

    // The constructor stands below the property, where csf's member order has it above; the
    // comment is on line 7.
    private const string Unordered
        = "public class Money\n"
        + "{\n"
        + "    public long Cents { get; }\n"
        + "\n"
        + "    public Money(long cents)\n"
        + "    {\n"
        + "        // whole cents only\n"
        + "        Cents   = cents;\n"
        + "    }\n"
        + "}\n";

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-refusal-run-")
            .FullName;

    static RefusalRunTests()
        => RunConsole.Install();

    [Fact]
    public async Task A_Check_Names_The_Line_In_The_File_As_It_Is_Though_Its_Members_Would_Move()
    {
        var path
            = Write(Unordered);

        var run
            = await RunWithoutTheCommentAsync(
                path,
                "--check");

        Assert.Equal(
            (2,
             "1 refused\n",
             $"error: {path}:7: csf cannot place the comment \"{Comment}\"; file left as it is\n"),
            (run.ExitCode,
             run.Output,
             run.Error));

        Assert.Equal(
            Unordered,
            File.ReadAllText(path));
    }

    [Fact]
    public async Task A_Refused_File_Names_The_Comment_And_Its_Line_And_Stays_As_It_Was()
    {
        var path
            = Write(Ordered);

        var run
            = await RunWithoutTheCommentAsync(path);

        Assert.Equal(
            (2,
             "1 refused\n",
             $"error: {path}:5: csf cannot place the comment \"{Comment}\"; file left as it is\n"),
            (run.ExitCode,
             run.Output,
             run.Error));

        Assert.Equal(
            Ordered,
            File.ReadAllText(path));

        // With the seam off the same file formats, and the run counts it.
        var formatted
            = await RunAsync(path);

        Assert.Equal(
            (0,
             $"formatted: {path}\n1 changed\n",
             ""),
            (formatted.ExitCode,
             formatted.Output,
             formatted.Error));
    }

    [Fact]
    public async Task A_Run_That_Keeps_The_Reorder_Names_The_Line_In_The_File_It_Wrote()
    {
        var path
            = Write(Unordered);

        var run
            = await RunWithoutTheCommentAsync(path);

        // The member reorder is written, so the comment is no longer on line 7: the line named
        // is where it stands in the file now.
        var writtenLine
            = File.ReadAllLines(path)
                .ToList()
                .FindIndex(
                    line => line.Contains(
                        Comment,
                        StringComparison.Ordinal))
            + 1;

        Assert.NotEqual(
            7,
            writtenLine);

        Assert.Equal(
            (2,
             "1 refused\n",
             $"error: {path}:{writtenLine}: csf cannot place the comment \"{Comment}\"; wrote the reorder output only, the file could not be formatted\n"),
            (run.ExitCode,
             run.Output,
             run.Error));
    }

    private string Write(
        string source)
    {
        File.WriteAllText(
            Path.Combine(
                _root,
                ".editorconfig"),
            "root = true\n");

        var path
            = Path.Combine(
                _root,
                "Money.cs");

        File.WriteAllText(
            path,
            source);

        return path;
    }

    // A run in which csf's output has lost the comment before the check reads it.
    private static async Task<CliRun> RunWithoutTheCommentAsync(
        string path,
        params string[] options)
    {
        RoundTripCheck.LostCommentForTesting
            .Value
            = Comment;

        try
        {
            return await RunAsync(
                path,
                options);
        }
        finally
        {
            RoundTripCheck.LostCommentForTesting
                .Value
                = null;
        }
    }

    private static async Task<CliRun> RunAsync(
        string path,
        params string[] options)
    {
        StringWriter error
            = new();

        StringWriter output
            = new();

        int exitCode;

        using (RunConsole.Use(
            error,
            output))
        {
            exitCode
                = await Program.RunInProcessAsync(
                    CommandLineOptions.Parse(
                        [
                            "--no-daemon",
                            ..options,
                            path,
                        ]),
                    [
                        path,
                    ]);
        }

        return new CliRun(
            error.ToString(),
            exitCode,
            output.ToString());
    }

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    private sealed record CliRun(
        string Error,
        int ExitCode,
        string Output);
}
