using Csf.Io;
using Xunit;

namespace Csf.Cli.Tests;

/// <summary>
/// A caller's own read is what the formatter formats and compares against: the file on disk
/// is not read again, so the result follows the given text, not the disk.
/// </summary>
public sealed class FormatRunnerAlreadyReadTests
{
    private const string Clean
        = "public class A { }\n";

    private const string Unformatted
        = "public class A\n{\n}\n";

    [Fact]
    public async Task The_Given_Read_Is_Formatted_Instead_Of_The_File()
    {
        var path
            = Path
                .Combine(
                    Path.GetTempPath(),
                    $"csf-already-read-{Guid.NewGuid():N}.cs");

        await File
            .WriteAllTextAsync(
                path,
                Unformatted);

        try
        {
            FormatRunner formatRunner
                = new();

            var cleanGiven
                = await formatRunner
                    .FormatAsync(
                        alreadyRead: new SourceFile(
                            path,
                            SourceEncoding.Utf8NoBom,
                            Clean),
                        checkOnly: true,
                        path: path,
                        useWorkspace: false);

            Assert
                .Equal(
                    FormatStatus.NoChange,
                    cleanGiven
                        .Status);

            var diskRead
                = await formatRunner
                    .FormatAsync(
                        checkOnly: true,
                        path: path,
                        useWorkspace: false);

            Assert
                .Equal(
                    FormatStatus.Changed,
                    diskRead
                        .Status);
        }
        finally
        {
            File
                .Delete(
                    path);
        }
    }
}
