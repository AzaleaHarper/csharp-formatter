using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// <c>CSF_FINE_TIMINGS=1</c> prints the fine-grained profile on its own. Audit CLI
/// (2026-12-13): it printed nothing unless <c>CSF_PHASE_TIMINGS=1</c> was also set, the
/// report having been written inside the phase-timings block.
/// </summary>
public sealed class FineTimingsProcessTests
    : IDisposable
{
    private readonly string _root
        = Directory
            .CreateTempSubdirectory(
                "csf-fine-timings-")
            .FullName;

    public void Dispose()
        => Directory
            .Delete(
                _root,
                recursive: true);

    [Fact]
    public async Task Fine_Timings_Alone_Print_The_Profile()
    {
        File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        ".editorconfig"),
                "root = true\n");

        File
            .WriteAllText(
                Path
                    .Combine(
                        _root,
                        "Orchard.cs"),
                "namespace N;\n\npublic class C\n{\n}\n");

        var run
            = await CsfProcess
                .RunAsync(
                    _root,
                    [
                        "--no-daemon",
                        "--no-workspace",
                        "--check",
                        "Orchard.cs"
                    ],
                    Path
                        .Combine(
                            _root,
                            "runtime"),
                    new Dictionary<string, string>
                    {
                        ["CSF_FINE_TIMINGS"] = "1",
                        ["CSF_PHASE_TIMINGS"] = "",
                    });

        Assert
            .Contains(
                "[perf] parse=",
                run
                    .StandardError);

        Assert
            .DoesNotContain(
                "[phase]",
                run
                    .StandardError);
    }
}
