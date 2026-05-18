using Csf.Workspace.Loading;
using Xunit;

namespace Csf.Workspace.Tests.Loading;

public sealed class TargetFrameworkTests
{
    [Fact]
    public void NetVersion_Is_Null_For_A_Non_Net_Moniker()
    {
        var targetFramework = new TargetFramework(
            "netstandard2.0");

        Assert.Null(
            targetFramework
                .NetVersion);
    }

    [Fact]
    public void NetVersion_Parses_The_Major_And_Minor_Of_A_Net_Moniker()
    {
        var targetFramework = new TargetFramework(
            "net9.0");

        Assert.Equal(
            9,
            targetFramework
                .NetVersion!
                .Major);

        Assert.Equal(
            0,
            targetFramework
                .NetVersion!
                .Minor);
    }
}
