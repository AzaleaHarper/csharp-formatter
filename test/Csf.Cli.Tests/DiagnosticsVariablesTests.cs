using System.Text.RegularExpressions;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// Every <c>CSF_*</c> variable csf's sources read is either a diagnostics switch, which keeps a
/// run out of the daemon, or one of the few that are not. A new switch left off the list would
/// reach the daemon, which reads some of them once and adds its timings up across runs.
/// </summary>
public sealed partial class DiagnosticsVariablesTests
{
    // Variables csf reads that change no run in the daemon: the routing switch itself.
    private static readonly string[] NotDiagnostics =
    [
        "CSF_NO_DAEMON"
    ];

    [Fact]
    public void A_Set_Switch_Keeps_The_Run_In_Its_Process()
    {
        Assert
            .True(
                DiagnosticsVariables
                    .AnySet(
                        new Dictionary<string, string>
                        {
                            ["CSF_PHASE_TIMINGS"] = "1",
                        }));

        Assert
            .False(
                DiagnosticsVariables
                    .AnySet(
                        new Dictionary<string, string>
                        {
                            ["CSF_PHASE_TIMINGS"] = "",
                            ["CSF_HOOK"] = "check",
                        }));
    }

    [Fact]
    public void Every_Variable_The_Sources_Read_Is_Classified()
    {
        var sources
            = Path
                .Combine(
                    RepoRoot(),
                    "src");

        var read
            = Directory
                .EnumerateFiles(
                    sources,
                    "*.cs",
                    SearchOption.AllDirectories)
                .Where(
                    path => !path
                        .Contains(
                            $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                            StringComparison.Ordinal))
                .SelectMany(
                    path => VariableName()
                        .Matches(
                            File
                                .ReadAllText(
                                    path))
                        .Select(
                            match => match
                                .Groups[1]
                                .Value))
                .ToHashSet(
                    StringComparer.Ordinal);

        Assert
            .Equal(
                read
                    .Order(
                        StringComparer.Ordinal),
                DiagnosticsVariables
                    .Names
                    .Concat(
                        NotDiagnostics)
                    .Order(
                        StringComparer.Ordinal));
    }

    private static string RepoRoot()
    {
        var folder
            = new DirectoryInfo(
                AppContext.BaseDirectory);

        while (folder is not null
            && !File
                .Exists(
                    Path
                        .Combine(
                            folder
                                .FullName,
                            "src",
                            "Csf.Cli",
                            "Csf.Cli.csproj")))
        {
            folder
                = folder
                    .Parent;
        }

        return folder
            ?.FullName
            ?? throw new InvalidOperationException(
                "the tests do not run inside the csf repository");
    }

    [GeneratedRegex("\"(CSF_[A-Z0-9_]+)\"")]
    private static partial Regex VariableName();
}
