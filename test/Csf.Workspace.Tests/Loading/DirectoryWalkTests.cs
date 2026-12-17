using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class DirectoryWalkTests
{
    [Fact]
    public void Ancestors_Yields_Start_Directory_Then_Walks_Up_To_Root()
    {
        // Pick a known nested path that exists on every .NET machine.
        var startDirectory
            = Path
                .GetTempPath()
                .TrimEnd(
                    Path.DirectorySeparatorChar);

        var ancestors
            = DirectoryWalk
                .Ancestors(
                    startDirectory)
                .ToList();

        // The first entry is the start directory itself.
        Assert
            .Equal(
                startDirectory,
                ancestors[0]);

        // Each subsequent entry is the parent of the previous one.
        for (
            var i = 1;
            i < ancestors.Count;
            i++)
        {
            Assert
                .Equal(
                    Path
                        .GetDirectoryName(
                            ancestors[i - 1]),
                    ancestors[i]);
        }

        // The walk must terminate at the root (no null in the list).
        Assert
            .All(
                ancestors,
                directory => Assert
                    .NotNull(
                        directory));

        // The last entry must be a root (GetDirectoryName returns null for a root).
        Assert
            .Null(
                Path
                    .GetDirectoryName(
                        ancestors[^1]));
    }
}
