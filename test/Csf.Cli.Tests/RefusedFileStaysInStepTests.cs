using Csf.Daemon;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A run over a small project in which csf refuses one file. When the cross-file parameter
/// reorder rewrote that file (the declaration, or a call of it), the file gets the reorder
/// and nothing else, so declaration and call still agree: without it the program computes
/// 3 − 10 where it meant 10 − 3. A refused file the reorder did not touch stays exactly as
/// it was. The refusal is made through <see cref="FormatRunner.RefusalForTesting"/>; each
/// case runs as a run of its own does and as a daemon's does, from a warm session, where
/// every file goes through the clean-file gate.
/// </summary>
[Collection("CommandLineEnv")]
public sealed class RefusedFileStaysInStepTests
    : IDisposable
{
    // Its constant stands below its method, where csf's member order has it first: the
    // refused file must not get that order.
    private const string Calc
        = "public static class Calc\n{\n    public static int Sub(int minuend, int amount) => minuend - amount;\n    public const int Zero = 0;\n}\n";

    // The parameter reorder's text of it, and no more.
    private const string CalcReordered
        = "public static class Calc\n{\n    public static int Sub(int amount, int minuend) => minuend - amount;\n    public const int Zero = 0;\n}\n";

    // Its constructor stands below its property, where csf's member order has it above; no
    // other file names it.
    private const string Money
        = "public readonly struct Money\n{\n    public long Cents { get; }\n    public Money(long cents) => Cents = cents;\n}\n";

    private const string Use
        = "public static class Use\n{\n    public static int Run() => Calc.Sub(10, 3);\n}\n";

    private const string UseReordered
        = "public static class Use\n{\n    public static int Run() => Calc.Sub(3, 10);\n}\n";

    private readonly string _root
        = Directory.CreateTempSubdirectory("csf-refused-in-step-")
            .FullName;

    static RefusedFileStaysInStepTests()
        => RunConsole.Install();

    public RefusedFileStaysInStepTests()
    {
        Write(
            "Lib.csproj",
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
            </Project>

            """);

        Write(
            "Calc.cs",
            Calc);

        Write(
            "Money.cs",
            Money);

        Write(
            "Use.cs",
            Use);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Refused_File_The_Reorder_Did_Not_Touch_Stays_As_It_Was(
        bool isWarm)
    {
        var before
            = File.ReadAllBytes(
                InRoot("Money.cs"));

        var run
            = await RunRefusingAsync(
                isWarm,
                "Money.cs");

        Assert.Equal(
            (2,
             $"error: {InRoot("Money.cs")}: unsupported syntax: made up; file left as it is\n"),
            (run.ExitCode,
             run.Error));

        Assert.Equal(
            before,
            File.ReadAllBytes(
                InRoot("Money.cs")));

        // The two other files are formatted, the reorder in both.
        Assert.Equal(
            ("2 changed, 1 refused",
             (true,
              true)),
            (LastLine(run.Output),
             Reordered()));
    }

    [Theory]
    [InlineData(
        false,
        "Calc.cs",
        CalcReordered)]
    [InlineData(
        true,
        "Calc.cs",
        CalcReordered)]
    [InlineData(
        false,
        "Use.cs",
        UseReordered)]
    [InlineData(
        true,
        "Use.cs",
        UseReordered)]
    public async Task A_Refused_File_The_Reorder_Rewrote_Gets_The_Reorder_And_Nothing_Else(
        bool isWarm,
        string refused,
        string written)
    {
        var run
            = await RunRefusingAsync(
                isWarm,
                refused);

        Assert.Equal(
            (2,
             $"error: {InRoot(refused)}: unsupported syntax: made up; wrote the parameter reorder only, the file could not be formatted\n"),
            (run.ExitCode,
             run.Error));

        // The refused file holds the parameter reorder in the layout and the member order
        // it was written in.
        Assert.Equal(
            written,
            File.ReadAllText(
                InRoot(refused)));

        // Declaration and call agree, whichever of the two was refused.
        Assert.Equal(
            ("2 changed, 1 refused",
             (true,
              true)),
            (LastLine(run.Output),
             Reordered()));
    }

    // A run over the project in which csf refuses the file of that name: a run of its own,
    // or one whose workspace comes from a warm session, as a daemon's does.
    private async Task<CliRun> RunRefusingAsync(
        bool isWarm,
        string refused)
    {
        StringWriter error
            = new()
            {
                NewLine = "\n",
            };

        StringWriter output
            = new()
            {
                NewLine = "\n",
            };

        var files
            = FileDiscovery.Discover(
                [
                    _root,
                ])
                .ToList();

        using var session
            = isWarm
            ? new WorkspaceSession(
                InRoot("Lib.csproj"),
                files)
            : null;

        int exitCode;

        FormatRunner.RefusalForTesting
            .Value
            = path => Path.GetFileName(path)
                == refused
                ? new NotImplementedException("made up")
                : null;

        try
        {
            using (RunConsole.Use(
                error,
                output))
            {
                exitCode
                    = await Program.RunInProcessAsync(
                        CommandLineOptions.Parse(
                            [
                                "--no-daemon",
                                _root,
                            ]),
                        files,
                        workspaceLoader: session is null
                            ? null
                            : new SessionLoader(session));
            }
        }
        finally
        {
            FormatRunner.RefusalForTesting
                .Value
                = null;
        }

        return new CliRun(
            OwnLines(error.ToString()),
            exitCode,
            output.ToString());
    }

    // What the run itself wrote to standard error. A warm session also notes what its
    // pre-pass planned ("csf daemon: ..."): the daemon's own log, which is not the client's.
    private static string OwnLines(
        string error)
        => string.Concat(
            error
                .Split(
                    '\n',
                    StringSplitOptions.RemoveEmptyEntries)
                .Where(
                    line => !line.StartsWith(
                        "csf daemon: ",
                        StringComparison.Ordinal))
                .Select(line => $"{line}\n"));

    private static string LastLine(
        string output)
        => output
            .TrimEnd('\n')
            .Split('\n')[^1];

    // Whether each of the two files holds the reorder: the declaration its parameters, the
    // call its arguments.
    private (bool Declaration, bool Call) Reordered()
        => (Squeezed("Calc.cs")
                .Contains(
                    "Sub(intamount,intminuend)",
                    StringComparison.Ordinal),
            Squeezed("Use.cs")
                .Contains(
                    "Calc.Sub(3,10)",
                    StringComparison.Ordinal));

    private string Squeezed(
        string name)
        => string.Concat(
            File.ReadAllText(
                InRoot(name))
                .Where(
                    character => !char.IsWhiteSpace(character)));

    private string InRoot(
        string name)
        => Path.Combine(
            _root,
            name);

    public void Dispose()
        => Directory.Delete(
            _root,
            recursive: true);

    private void Write(
        string name,
        string text)
        => File.WriteAllText(
            InRoot(name),
            text);

    private sealed record CliRun(
        string Error,
        int ExitCode,
        string Output);
}
