using System.IO;
using System.Threading.Tasks;
using Csf.Cli;
using Xunit;

namespace Csf.Cli.Tests;

public sealed class ParameterReorderPrePassTests
{
    [Fact]
    public async Task RunAsync_Disables_Reorder_And_Reports_A_Reason_When_No_Project_Is_Found()
    {
        var directoryInfo
            = Directory.CreateTempSubdirectory();

        try
        {
            // A loose .cs file with no enclosing project: the loader cannot build a
            // sound compilation, so parameter reorder is skipped for the run.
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
                    ]);

            Assert.Empty(
                result
                    .InScope);

            Assert.NotNull(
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
