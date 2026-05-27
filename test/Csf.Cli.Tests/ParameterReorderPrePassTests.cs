using System.IO;
using System.Threading.Tasks;
using Csf.Cli;
using Xunit;

namespace Csf.Cli.Tests;

public sealed class ParameterReorderPrePassTests
{
    [Fact]
    public async Task RunAsync_Skips_Reorder_Silently_When_No_Project_Is_Found()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            // A loose .cs file with no enclosing project: true file-only mode.
            // The reorder cannot run, but no disabled-reason is surfaced (no
            // degradation — the workspace simply has nothing to publish).
            var loosePath
                = Path.Combine(
                    directoryInfo
                        .FullName,
                    "Loose.cs");

            File.WriteAllText(
                loosePath,
                "class Loose { void M(int b, int a) { } }");

            var result
                = await ParameterReorderPrePass.RunAsync(
                    [
                        loosePath
                    ],
                    memberReorderEnabled: true,
                    parameterReorderEnabled: true);

            Assert.Empty(
                result
                    .InScope);

            Assert.Null(
                result
                    .ReorderDisabledReason);

            Assert.Empty(
                result
                    .OutOfScope);
        }
        finally
        {
            directoryInfo
                .Delete(
                    recursive: true);
        }
    }
}
